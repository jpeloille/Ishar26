#!/usr/bin/env python3
"""Instrumente le temoin `maestun/alis` pour qu'il soit comparable au notre.

Le temoin n'est pas une autorite — a chaque desaccord c'est `START.EXE` qui
tranche — mais c'est le seul moyen d'avoir une trace de reference. Encore
faut-il que les deux executions soient comparables, et une reimplementation
telle qu'elle est livree ne l'est pas : elle tire au hasard, elle attend une
touche qui ne vient jamais, et elle ne dit rien de ce qu'elle affiche.

Quatre entrees, donc, toutes par variable d'environnement :

    ALIS_SEED=<n>              fige la graine du generateur
    ALIS_KEYFRAME=img[:code],  enfonce une touche a l'image dite, deux images
                               durant ; le code est de l'ASCII, le meme espace
                               que `ISHAR_AUTOKEY` de notre cote
    ALIS_SHOTS=<rep>:<pas>     une image PPM tous les <pas> tours
    ALIS_NOTES=<fichier>       le journal des evenements du sequenceur

Et une preparation du repertoire de jeu : voir `preparer_donnees`.

Plus un correctif qui n'est pas une instrumentation mais une correction : le
temoin annonce du CGA la ou `START.EXE` etablit du VGA (`IMG:0F49`).

    Usage :  python3 instrumenter.py [<repertoire du clone>]

Le repertoire par defaut est `~/Builds/alis-temoin`. Le script est idempotent :
un correctif deja pose est signale et saute.

Pourquoi ce fichier existe
--------------------------
La premiere version de cette instrumentation vivait dans `/tmp`. Un
redemarrage l'a effacee, avec les traces de reference et les planches
d'images. Reconstruire a demande de fouiller un journal de conversation de
31 Mo. L'etalon d'un travail differentiel ne se range pas dans un repertoire
temporaire : il se versionne avec ce qu'il mesure.
"""
import os
import subprocess
import sys

DEFAUT = os.path.expanduser('~/Builds/alis-temoin')
DEPOT = 'https://github.com/maestun/alis'

# Le commit sur lequel tout le dossier a ete mesure. Les ancres ci-dessous en
# dependent : si un `git pull` les casse, revenir a celui-la.
COMMIT = '19a95afdc07b45d997467806d4dd1bf83c5f8076'


class Correctif:
    """Un remplacement textuel, avec de quoi savoir s'il est deja pose."""

    def __init__(self, fichier, avant, apres, marque, titre):
        self.fichier, self.avant, self.apres = fichier, avant, apres
        self.marque, self.titre = marque, titre

    def poser(self, racine):
        chemin = os.path.join(racine, self.fichier)
        s = open(chemin).read()
        if self.marque in s:
            print(f"  = {self.titre} (deja pose)")
            return False
        if self.avant not in s:
            raise SystemExit(
                f"  ! {self.titre} : ancre introuvable dans {self.fichier}.\n"
                f"    Le depot a bouge ; revenir au commit {COMMIT[:12]}.")
        open(chemin, 'w').write(s.replace(self.avant, self.apres, 1))
        print(f"  + {self.titre}")
        return True


CORRECTIFS = [
    # -- VGA, pas CGA ------------------------------------------------------
    # Ce n'est pas une instrumentation : le temoin se trompe de mode video
    # pour la version PC. START.EXE lit ss:[2894] = 5 en IMG:0F49, ce qui vaut
    # 2004 et non 2000.
    Correctif(
        'src/sys/sys.c',
        'case EPlatformPC:           return 2000;',
        'case EPlatformPC:           return 2004; '
        '// VGA (START.EXE IMG:0F49 : ss:[2894]=5 -> +4)',
        'return 2004;',
        'mode video VGA pour la version PC'),

    # -- ALIS_SEED ---------------------------------------------------------
    # Le tirage est une ENTREE, pas du code : deux executions qui ne tirent
    # pas la meme chose divergent sans qu'aucune ait tort.
    Correctif(
        'src/sys/sys.c',
        'u16 sys_random(void) {\n    return rand() & 0xffff;',
        'u16 sys_random(void) {\n'
        '    // ALIS_SEED=<n> : fige le tirage, pour que deux executions\n'
        '    // restent comparables pas a pas.\n'
        '    if (getenv("ALIS_SEED")) return (u16)atoi(getenv("ALIS_SEED"));\n'
        '    return rand() & 0xffff;',
        'ALIS_SEED',
        'graine forcable (ALIS_SEED)'),

    # -- le compteur d'images ---------------------------------------------
    # Il s'incremente la ou l'ordonnanceur boucle la chaine des taches, donc
    # une fois par tour complet : c'est l'unite comparable au « tic » de notre
    # cote.
    Correctif(
        'src/alis.c',
        '''        alis.varD5 = xread16(alis.atent + 4 + alis.varD5);
        if (alis.varD5 == 0)
        {
            alis.script = ENTSCR(alis.varD5);
            draw();''',
        '''        alis.varD5 = xread16(alis.atent + 4 + alis.varD5);
        if (alis.varD5 == 0)
        {
            alis.script = ENTSCR(alis.varD5);
            alis_frame_counter++;
            draw();''',
        'alis_frame_counter++',
        'compteur d\'images'),

    Correctif(
        'src/alis.c',
        'extern s32 testIndex;',
        'unsigned long alis_frame_counter = 0;\nextern s32 testIndex;',
        'unsigned long alis_frame_counter = 0;',
        'declaration du compteur'),

    # -- ALIS_KEYFRAME -----------------------------------------------------
    # La touche est une ENTREE elle aussi. Deux images de maintien suffisent :
    # c'est ce que fait notre banc d'essai, qui relache au tic+2.
    Correctif(
        'src/sys/sys.c',
        'u8 io_inkey(void)\n{',
        '''extern unsigned long alis_frame_counter;

u8 io_inkey(void)
{
    // ALIS_KEYFRAME=image[:code],... — le code est de l'ASCII, le meme espace
    // que celui que le jeu recoit et que notre ISHAR_AUTOKEY emploie. La
    // touche tient DEUX images, comme de l'autre cote.
    {
        const char *kf = getenv("ALIS_KEYFRAME");
        if (kf) {
            char buf[256]; snprintf(buf, sizeof buf, "%s", kf);
            for (char *tok = strtok(buf, ","); tok; tok = strtok(NULL, ",")) {
                char *sep = strchr(tok, ':');
                unsigned long n = (unsigned long)atol(tok);
                int code = sep ? (int)strtol(sep + 1, NULL, 0) : 0x0d;
                if (alis_frame_counter >= n && alis_frame_counter < n + 2)
                    return (u8)code;
            }
        }
    }
''',
        'ALIS_KEYFRAME',
        'touche automatique (ALIS_KEYFRAME)'),

    # -- ALIS_SHOTS --------------------------------------------------------
    # Un etalon au pixel, et pas seulement a l'instruction. Le repertoire doit
    # exister : `fopen` n'en cree pas.
    Correctif(
        'src/sys/sys_sdl2.c',
        'void sys_render(pixelbuf_t buffer) {\n    \n    SDL_SemWait(render_sem);',
        '''extern unsigned long alis_frame_counter;

// ALIS_SHOTS=<repertoire>:<pas> : une image PPM tous les <pas> tours, pour
// disposer d'un etalon au pixel et pas seulement a l'instruction. Le
// repertoire doit exister — fopen n'en cree pas, et l'echec est silencieux.
static void alis_dump_ppm(pixelbuf_t b)
{
    static long dernier = -1;
    const char *spec = getenv("ALIS_SHOTS");
    if (!spec || !b.data || !b.palette) return;
    char rep[512]; long pas = 1;
    const char *sep = strrchr(spec, ':');
    if (!sep) return;
    snprintf(rep, sizeof rep, "%.*s", (int)(sep - spec), spec);
    pas = atol(sep + 1); if (pas < 1) pas = 1;
    long n = (long)(alis_frame_counter / pas);
    if (n == dernier) return;
    dernier = n;
    char chemin[600];
    snprintf(chemin, sizeof chemin, "%s/tic%05lu.ppm", rep, alis_frame_counter);
    FILE *f = fopen(chemin, "wb");
    if (!f) return;
    fprintf(f, "P6\\n%d %d\\n255\\n", b.w, b.h);
    for (int i = 0; i < b.w * b.h; i++) {
        u8 c = b.data[i];
        fputc(b.palette[c * 4 + 0], f);
        fputc(b.palette[c * 4 + 1], f);
        fputc(b.palette[c * 4 + 2], f);
    }
    fclose(f);
}

void sys_render(pixelbuf_t buffer) {

    alis_dump_ppm(buffer);
    SDL_SemWait(render_sem);''',
        'ALIS_SHOTS',
        'planches PPM (ALIS_SHOTS)'),

    # -- ALIS_NOTES --------------------------------------------------------
    # Comparer le sequenceur sans passer par l'audio : les deux moteurs ne
    # re-echantillonnent pas pareil, mais ils declenchent les memes notes aux
    # memes lignes, ou bien l'un des deux a tort.
    Correctif(
        'src/audio/music_v2.c',
        '''u32 mv2_soundvoix(u32 noteat, sAudioVoice *voice)
{
    u32 notedata = xread32be(noteat);''',
        '''// ALIS_NOTES=<fichier> : journal des evenements de notes, pour comparer le
// sequenceur d'un interprete a l'autre sans passer par l'audio.
static FILE *alis_notes = NULL;
static int alis_notes_essaye = 0;

u32 mv2_soundvoix(u32 noteat, sAudioVoice *voice)
{
    u32 notedata = xread32be(noteat);
    if (!alis_notes_essaye) {
        alis_notes_essaye = 1;
        const char *n = getenv("ALIS_NOTES");
        if (n) alis_notes = fopen(n, "w");
    }
    if (alis_notes) {
        int voie = (int)(voice - &mv2a.voices[0]);
        fprintf(alis_notes, "%d %d %d %04x %02x %02x\\n",
                mv2a.muptr, mv2a.mucnt, voie,
                (unsigned)(notedata >> 16) & 0xffff,
                (unsigned)(notedata >> 8) & 0xff,
                (unsigned)notedata & 0xff);
        fflush(alis_notes);
    }''',
        'ALIS_NOTES',
        'journal des notes (ALIS_NOTES)'),
]


def cloner(racine):
    if os.path.isdir(os.path.join(racine, '.git')):
        print(f"clone deja present : {racine}")
        return
    os.makedirs(os.path.dirname(racine), exist_ok=True)
    print(f"clonage de {DEPOT} vers {racine}")
    subprocess.run(['git', 'clone', '--quiet', DEPOT, racine], check=True)
    subprocess.run(['git', '-C', racine, 'checkout', '--quiet', COMMIT], check=True)


def preparer_donnees(rep):
    """Prepare le repertoire de jeu du temoin.

    Deux pieges, et le second a coute une passe entiere.

    1. `MAIN.IO` teste l'existence de `main.io` et de `mcave.io` en MINUSCULES
       (`oexistf`, mode 9C) des la 140-ieme instruction, et branche sur le
       resultat. DOS ne distinguait pas la casse ; Linux si. On pose donc un
       lien en minuscules a cote de chaque fichier.

    2. Bien plus sournois : `sys_fexists` du temoin fait
       `fopen(strlower(path))` — il met **tout le chemin** en minuscules,
       REPERTOIRES COMPRIS. Un jeu range dans `~/Builds/ishar-data` est cherche
       dans `/home/.../builds/ishar-data`, qui n'existe pas. Le repertoire doit
       donc etre entierement en minuscules ; ce script le verifie et le dit.

    Le differentiel divergeait au pas 147 sans qu'aucune des deux machines ait
    tort — le premier remede seul n'y suffisait pas.
    """
    if rep != rep.lower():
        raise SystemExit(
            f"  ! {rep} contient une majuscule.\n"
            f"    `sys_fexists` du temoin met tout le chemin en minuscules\n"
            f"    (fopen(strlower(path))) : il ne trouvera aucun fichier.\n"
            f"    Ranger le jeu dans un chemin tout en minuscules.")
    n = 0
    for f in sorted(os.listdir(rep)):
        bas = f.lower()
        if bas == f or os.path.lexists(os.path.join(rep, bas)):
            continue
        os.symlink(f, os.path.join(rep, bas))
        n += 1
    print(f"{n} lien(s) en minuscules dans {rep}")


def batir(racine):
    b = os.path.join(racine, 'b')
    if not os.path.isdir(b):
        subprocess.run(['cmake', '-S', racine, '-B', b], check=True)
    subprocess.run(['cmake', '--build', b, '-j8'], check=True)
    print(f"\ntemoin bati : {os.path.join(b, 'alis')}")


if __name__ == '__main__':
    racine = sys.argv[1] if len(sys.argv) > 1 else DEFAUT
    cloner(racine)
    print("correctifs :")
    for c in CORRECTIFS:
        c.poser(racine)
    batir(racine)

    # Le repertoire de jeu du temoin, s'il existe deja.
    donnees = os.path.expanduser('~/ishar-data')
    if os.path.isdir(donnees):
        preparer_donnees(donnees)

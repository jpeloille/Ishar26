namespace Ishar.Vm;

/// <summary>
/// Un son numérisé, tel qu'un bloc de type <c>0x01</c> le porte.
/// </summary>
/// <remarks>
/// L'en-tête fait seize octets et le corps suit :
/// <code>
/// [0]      type = 0x01
/// [1]      cadence par défaut          (IMG:0630E : sert si l'opérande est nul)
/// [2..3]   longueur TOTALE du bloc     (IMG:06315 : moins 0x10 pour le corps)
/// [4..0F]  réservé
/// [0x10..] les échantillons, huit bits SIGNÉS
/// </code>
/// La cadence est en milliers d'échantillons par seconde : <c>IMG:06336</c>
/// multiplie l'octet par 1000. Les sons de <c>PRESON.IO</c> portent 8 et 5,
/// soit 8 kHz et 5 kHz.
/// </remarks>
public readonly record struct Echantillon(byte[] Donnees, int Cadence)
{
    /// <summary>Lit un bloc de son. Rend <c>null</c> si ce n'en est pas un.</summary>
    public static Echantillon? Lire(VmMemory memoire, int bloc, byte cadenceImposee)
    {
        if (memoire.ReadByte(bloc) != 0x01)
            return null;

        var taille = memoire.ReadWord(bloc + 2) - 0x10;   // IMG:06318 : sub cx, 0x10
        if (taille <= 0)
            return null;

        var cadence = cadenceImposee != 0 ? cadenceImposee : memoire.ReadByte(bloc + 1);
        if (cadence == 0)
            return null;

        var donnees = new byte[taille];
        for (var i = 0; i < taille; i++)
            donnees[i] = memoire.ReadByte(bloc + 0x10 + i);

        return new Echantillon(donnees, cadence * 1000);   // IMG:06336
    }
}

/// <summary>
/// La partie sonore de la machine : ce que les opcodes écrivent, et le rendu
/// que l'appareil choisi en fait.
/// </summary>
/// <remarks>
/// <para>
/// <c>START.EXE</c> porte plusieurs pilotes, aiguillés par <c>ss:[0x2890]</c>
/// (<c>IMG:08BF0</c>). Les deux que nous rendons sont franchement différents,
/// et pas seulement par la qualité :
/// </para>
/// <list type="bullet">
///   <item><description><b>Haut-parleur interne</b> (<c>ss:[0x2890] = 1</c>) —
///   <c>IMG:08C2E</c> programme le canal 2 du PIT en mode 3 et pousse un
///   diviseur : un ton carré, sans nuance de volume. Il joue <b>aussi</b> les
///   sons numérisés — <c>IMG:087F3</c> ne refuse que l'appareil 0 — mais par la
///   seule commande dont il dispose, le bit 1 du port <c>0x61</c> : de la
///   modulation de largeur sur <b>un bit</b>.</description></item>
///   <item><description><b>AdLib</b> (<c>ss:[0x2890] = 2</c>) — le pilote
///   diffuse les échantillons par le registre de niveau de l'OPL
///   (<c>IMG:093B7</c> : <c>(0x3F − v) &amp; 0x3F</c>), donc sur <b>six
///   bits</b>.</description></item>
/// </list>
/// <para>
/// Le mélange se fait ici, en flottant, puis se quantifie selon l'appareil :
/// c'est la quantification qui fait le grain de chacun.
/// </para>
/// </remarks>
public sealed class Son
{
    /// <summary>Fréquence de l'horloge du PIT, en hertz — le quartz de la carte mère.</summary>
    public const double HorlogePit = 1193181.6666;

    private readonly object _verrou = new();

    // La voix numérisée : le son en cours, sa position, sa priorité.
    private byte[]? _donnees;
    private double _position;
    private double _pas;                    // avancement par échantillon de sortie
    private sbyte _priorite = Repos;   // cs:[0xCEBB] — 0x80 quand rien ne joue

    // La voix carrée du haut-parleur.
    private int _diviseur;                  // 0 = muet
    private double _phase;

    /// <summary>L'appareil, tel que <c>START.STP</c> l'a choisi.</summary>
    public Sonorisation Appareil { get; set; } = Sonorisation.Adlib;

    /// <summary>
    /// Volume des <b>bruitages</b>, <c>ss:[0xDFE]</c>. Celui de la musique est
    /// une autre case, <c>ss:[0xCDB]</c>, que porte <see cref="Musique"/>.
    /// </summary>
    public byte Volume { get; set; } = 0x40;

    /// <summary>Cadence de la musique, <c>ccadence</c> (<c>IMG:060EB</c>).</summary>
    public short Cadence { get; set; }

    /// <summary>Numéro du bloc de musique demandé, ou <c>-1</c>.</summary>
    public short BlocMusique { get; set; } = -1;

    /// <summary>Le lecteur de module — quatre voies d'échantillons.</summary>
    public Musique Lecteur { get; } = new();

    private double[] _melangeMusique = [];

    /// <summary>Vrai tant qu'un son numérisé est en cours.</summary>
    public bool Occupe
    {
        get { lock (_verrou) return _donnees is not null; }
    }

    /// <summary>
    /// <c>op_9D csound</c> — lance un son numérisé. Le dernier demandé l'emporte.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>IMG:08805</c> arbitre : la priorité du nouveau son est comparée à
    /// CINQ, et il est rejeté s'il perd contre l'une d'elles. Quatre sont les
    /// voies du traqueur (<c>cs:[0xDEAE]</c>, <c>0xDEBE</c>, <c>0xDECE</c>,
    /// <c>0xDEDE</c>, espacées de <c>0x10</c>) ; la cinquième,
    /// <c>cs:[0xCEBB]</c>, est le bruitage en cours.
    /// </para>
    /// <para>
    /// <b>Et cet arbitrage s'applique toujours.</b> <c>IMG:0880F</c> a l'air de
    /// le sauter quand l'appareil offre plusieurs voies — <c>cmp byte
    /// cs:[0xE93E], 1 ; ja</c> — mais <c>ja</c> est un « strictement
    /// au-dessus », et cet octet ne vaut jamais que 0 (sa valeur statique) ou 1
    /// (<c>IMG:08D2C</c>, <c>IMG:08D6F</c>). Le saut est mort.
    /// </para>
    /// <para>
    /// La comparaison contre le bruitage en cours est portée ici : <c>0x80</c>
    /// au repos, donc n'importe quoi passe quand rien ne joue. Les quatre voies
    /// du traqueur ne le sont pas — leur champ de priorité n'a pas été lu, et
    /// un arbitrage inventé serait pire qu'un arbitrage partiel avoué.
    /// </para>
    /// </remarks>
    /// <returns>Faux si le son a été refusé.</returns>
    public bool Jouer(Echantillon echantillon, sbyte priorite)
    {
        lock (_verrou)
        {
            if (priorite < _priorite)                 // IMG:0882D
                return false;

            _donnees = echantillon.Donnees;
            _position = 0;
            _priorite = priorite;                     // IMG:0883A
            _pas = echantillon.Cadence / (double)FrequenceSortie;
            return true;
        }
    }

    /// <summary><c>cs:[0xCEBB] = 0x80</c> (<c>IMG:088C9</c>) — aucun bruitage.</summary>
    private const sbyte Repos = -128;

    /// <summary>
    /// <c>IMG:08C32</c> — pose la fréquence de la voix carrée par son diviseur
    /// de PIT. Zéro fait taire.
    /// </summary>
    public void Ton(int diviseur)
    {
        lock (_verrou)
        {
            _diviseur = diviseur;
            _volumeTon = diviseur == 0 ? 0 : 1;
            _decroissance = 0;
            if (diviseur == 0)
                _phase = 0;
        }
    }

    private double _volumeTon;
    private double _decroissance;

    /// <summary>
    /// <c>op_6D cding</c> — un ton qui s'éteint. <paramref name="duree"/> est
    /// en tics du lecteur, à 50 Hz, et le volume décroît linéairement dessus
    /// (<c>dvolson = volson / longson</c>).
    /// </summary>
    public void Bip(int diviseur, int volume, int duree)
    {
        if (diviseur <= 0 || duree <= 0)
            return;

        _diviseur = diviseur;
        _phase = 0;
        _volumeTon = Math.Clamp(volume / 64.0, 0, 1);
        _decroissance = _volumeTon / (duree * Musique.EchantillonsParTic);
    }

    /// <summary><c>op_A1 cdelsound</c> — coupe les bruitages (<c>IMG:06379</c>).</summary>
    public void Taire()
    {
        lock (_verrou)
        {
            _donnees = null;
            _diviseur = 0;
            _volumeTon = 0;
            _priorite = Repos;      // sinon plus rien de priorite negative ne passerait
        }
    }

    /// <summary>Verrouille le mélange autour d'une action du lecteur.</summary>
    public void SousVerrou(Action action)
    {
        lock (_verrou)
            action();
    }

    /// <summary>Fréquence d'échantillonnage de la sortie, en hertz.</summary>
    public const int FrequenceSortie = 44100;

    /// <summary>
    /// Remplit un tampon monophonique 16 bits signés. Appelé par la sortie
    /// audio, sur son propre fil : d'où le verrou.
    /// </summary>
    public void Restituer(Span<short> tampon)
    {
        lock (_verrou)
        {
            if (Appareil == Sonorisation.Aucun)
            {
                tampon.Clear();
                return;
            }

            var gainBruitage = Volume / 64.0;

            // La musique se mélange d'abord : son séquenceur bat à 50 Hz, une
            // cadence qui lui est propre et qui ne doit rien au tic de la VM.
            if (_melangeMusique.Length < tampon.Length)
                _melangeMusique = new double[tampon.Length];

            var musique = _melangeMusique.AsSpan(0, tampon.Length);
            musique.Clear();
            Lecteur.Melanger(musique);

            for (var i = 0; i < tampon.Length; i++)
            {
                var v = musique[i];

                // La voix numérisée.
                if (_donnees is { } d)
                {
                    var index = (int)_position;
                    if (index >= d.Length)
                    {
                        _donnees = null;
                        _priorite = Repos;
                    }
                    else
                    {
                        // Huit bits SIGNÉS — la courbe `0a 08 06 03 ff fb f7`
                        // ne traverse zéro que dans cette lecture.
                        v += (sbyte)d[index] / 256.0 * gainBruitage;
                        _position += _pas;
                    }
                }

                // Tout ce qui précède — musique et bruitage — est mélangé en
                // LOGICIEL par le pilote, puis poussé à l'appareil. C'est donc
                // ICI que le grain s'applique, sur le mélange entier, et pas
                // sur une voix seule :
                //
                //   AdLib        six bits, par le registre de niveau de l'OPL
                //                (IMG:093B7 : (0x3F − v) & 0x3F)
                //   haut-parleur UN bit, le seul que le port 0x61 sache
                //                pousser, d'où le grésillement
                v = Appareil switch
                {
                    Sonorisation.HautParleur => UnBit(v),
                    Sonorisation.SoundBlaster => Tenir(Quantifier(v, 8), CadenceSoundBlaster),
                    _ => Quantifier(v, 6),
                };

                // La voix carrée ne passe pas par le grain ci-dessus : sur le
                // haut-parleur c'est le canal 2 du PIT, un autre matériel, dont
                // la fréquence vaut 1 193 182 / diviseur (IMG:08C32).
                //
                // Sur AdLib et Sound Blaster ce n'est PAS un carré du PIT mais
                // une note de l'OPL : IMG:090E1 pose le niveau (registre 0x40)
                // et IMG:09105 la hauteur (registres 0xA0/0xB0) à partir du même
                // champ [di+0x0A]. Ce chemin-là n'est pas porté — `cding`, qui
                // s'en sert, est encore au repli — et on rend le carré faute de
                // mieux. À corriger le jour où l'OPL sera synthétisé.
                if (_diviseur > 0 && _volumeTon > 0)
                {
                    var f = HorlogePit / _diviseur;
                    _phase += f / FrequenceSortie;
                    if (_phase >= 1.0)
                        _phase -= Math.Floor(_phase);
                    v += (_phase < 0.5 ? 0.5 : -0.5) * _volumeTon;

                    if (_decroissance > 0)
                        _volumeTon = Math.Max(0, _volumeTon - _decroissance);
                }

                tampon[i] = (short)Math.Clamp(v * 24000, -32000, 32000);
            }
        }
    }

    /// <summary>
    /// Cadence de mixage du pilote Sound Blaster, en hertz — lue dans son
    /// segment de données (<c>ds:[0xD3] = 12000</c>).
    /// </summary>
    public const int CadenceSoundBlaster = 12000;

    private double _tenue;
    private double _phaseTenue;

    /// <summary>
    /// Échantillonne et maintient à <paramref name="cadence"/> hertz.
    /// </summary>
    /// <remarks>
    /// Le convertisseur ne reçoit que 12 000 valeurs par seconde : tout ce qui
    /// se passe entre deux est perdu, et ce qui dépasse 6 kHz revient replié.
    /// Rendre à 44 100 sans cette étape donnerait un son <b>meilleur</b> que
    /// celui de la carte — ce qui n'est pas le but.
    /// </remarks>
    private double Tenir(double v, int cadence)
    {
        _phaseTenue += cadence / (double)FrequenceSortie;
        if (_phaseTenue >= 1.0)
        {
            _phaseTenue -= Math.Floor(_phaseTenue);
            _tenue = v;
        }

        return _tenue;
    }

    /// <summary>Ramène une valeur de −0,5 à +0,5 sur <paramref name="bits"/> bits.</summary>
    private static double Quantifier(double v, int bits)
    {
        var pas = 1.0 / (1 << bits);
        return Math.Round(v / pas) * pas;
    }

    private double _erreur;

    /// <summary>
    /// Un seul bit, avec report d'erreur — un haut-parleur qu'on ne peut que
    /// brancher ou débrancher, poussé bien plus vite que le son qu'il rend : la
    /// moyenne suit le signal, le reste part en grésillement.
    /// </summary>
    /// <remarks>
    /// <b>Ceci est un modèle, pas une lecture.</b> Ce qui est établi, c'est que
    /// l'appareil 1 joue bien les sons numérisés (<c>IMG:087F3</c> ne refuse
    /// que l'appareil 0) et qu'il ne dispose que du bit 1 du port <c>0x61</c>.
    /// La boucle qui pousse chaque octet pour <c>cs:[0xE940] == 1</c> n'a pas
    /// été retrouvée : si elle recharge le PIT par échantillon, la résolution
    /// réelle avoisine sept bits et non un, et le timbre serait moins rêche.
    /// </remarks>
    private double UnBit(double v)
    {
        var vise = v + _erreur;
        var sortie = vise >= 0 ? 0.5 : -0.5;
        _erreur = vise - sortie;
        return sortie * 0.6;                              // le haut-parleur est sourd
    }
}

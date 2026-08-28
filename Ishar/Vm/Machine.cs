using Ishar.Io;

namespace Ishar.Vm;

/// <summary>
/// La machine virtuelle d'Ishar : construction de l'image mémoire, initialisation,
/// ordonnanceur et boucle d'interprétation.
/// </summary>
/// <remarks>
/// <para>
/// Correspondances avec l'image dépaquetée (voir <c>master/re/FINDINGS-SUITE.md</c>) :
/// </para>
/// <list type="table">
///   <item><term><c>IMG:025E5</c></term><description>prologue : charge <c>MAIN.IO</c>, met l'index de tâche à 0, saute dans l'ordonnanceur</description></item>
///   <item><term><c>IMG:076CF</c></term><description>disposition mémoire — portée par <see cref="MainImage"/></description></item>
///   <item><term><c>IMG:0813C</c></term><description>chaînage de la table d'objets</description></item>
///   <item><term><c>IMG:0785F</c></term><description>chaînage des contextes de 38 octets</description></item>
///   <item><term><c>IMG:02632</c></term><description>ordonnanceur</description></item>
///   <item><term><c>IMG:026EB</c></term><description>boucle d'interprétation</description></item>
/// </list>
/// </remarks>
public sealed class Machine
{
    /// <summary>
    /// Taille d'un nœud d'affichage, 38 octets (<c>IMG:07894</c> :
    /// <c>add si, 0x26</c>).
    /// </summary>
    /// <remarks>
    /// Ce n'est <b>pas</b> la taille d'un contexte d'exécution : celui-ci fait
    /// <c>0x34</c> octets, littéral employé par <see cref="CreateObjectFrom"/>
    /// et confirmé par la borne où l'anneau de messages se referme. La routine
    /// <c>IMG:0785F</c> initialise la zone des nœuds d'affichage — son premier
    /// enregistrement reçoit <c>[+0x16] = 0x13F</c> et <c>[+0x18] = 0xC7</c>,
    /// soit le rectangle 320 × 200.
    /// </remarks>
    public const int RecordSize = 0x26;

    /// <summary>Champ « pointeur lointain vers le bloc de script », <c>es:[bp-0x14]</c>.</summary>
    public const int FieldScriptBlock = -0x14;

    /// <summary>Champ « pointeur de pile de la VM », <c>es:[bp-0x0A]</c>.</summary>
    public const int FieldStackPointer = -0x0A;

    /// <summary>Champ d'état testé par l'ordonnanceur, <c>es:[bp-0x24]</c>.</summary>
    public const int FieldStatus = -0x24;

    /// <summary>Taille d'une entrée de la table d'objets (<c>IMG:0814B</c> : <c>add bx, 6</c>).</summary>
    public const int ObjectEntrySize = 6;

    private readonly Trace _trace;

    /// <summary>Le journal d'exécution — pour le rapport d'arrêt.</summary>
    public Trace Trace => _trace;

    /// <summary>
    /// Écrit ce qu'il faut pour comprendre un arrêt : la queue de la trace, les
    /// remarques, l'état des compteurs.
    /// </summary>
    /// <remarks>
    /// Une partie jouée ne se rejoue pas. Si le rapport n'est pas écrit au
    /// moment où ça casse, l'information est perdue — et c'est justement quand
    /// on joue qu'on emprunte les chemins qu'aucune mesure ne traverse. Le
    /// fichier va dans le répertoire des sauvegardes, ou dans le répertoire
    /// courant à défaut ; <c>ISHAR_RAPPORT</c> le déplace.
    /// </remarks>
    public void EcrireRapport(Exception ex, int tic, string nom = "arret.txt")
    {
        try
        {
            var chemin = Environment.GetEnvironmentVariable("ISHAR_RAPPORT");
            if (string.IsNullOrEmpty(chemin) || nom != "arret.txt")
            {
                var rep = RepertoireSauvegardes;
                if (rep is not null)
                    Directory.CreateDirectory(rep);
                chemin = Path.Combine(rep ?? ".", nom);
            }

            using (var w = new StreamWriter(chemin))
            {
                w.WriteLine($"ARRET au tic {tic} : {ex.GetType().Name}");
                w.WriteLine(ex.Message);
                w.WriteLine();
                w.WriteLine(ex.StackTrace);
                w.WriteLine();
                w.WriteLine($"contexte {Context:X5}, PC {Pc:X5}, dx {Dx}");
                w.WriteLine($"tri d'affichage : {ExAequoTri} ex aequo, {DesordreTri} en desordre, "
                            + $"{ChainesCassees} chaine(s) bouclee(s)");
                if (_recordFreeHead == 0)
                    AuditReservoir();
                w.WriteLine($"enregistrements : {_recordsPris} pris, {_recordsRendus} rendus,"
                            + $" crete {_recordsCrete}, {_recordsPris - _recordsRendus} tenus"
                            + (_recordFreeHead == 0 ? "  — RESERVOIR A SEC" : ""));
                w.WriteLine($"budgets de pas epuises : {_budgetsEpuises}");
                w.WriteLine($"contextes : {_contextesNes} nes, {_contextesRendus} rendus, "
                            + $"{_contextesReutilises} repris, {_contextesLibres.Count} trou(s) "
                            + $"de {OctetsLibres} o, alloc {_allocPtr:X5}"
                            + (_recordsDebut != 0 && _allocPtr > _recordsDebut
                                ? "  — DANS LE RESERVOIR" : ""));
                w.WriteLine($"souris ({MouseX}, {MouseY}) boutons {MouseButtons}");
                w.WriteLine($"trace direct : {PixelsPoses.Count} pixel(s), "
                            + $"{RectanglesPoses.Count} rectangle(s)");
                w.WriteLine($"ressources chargees : "
                            + string.Join(", ", _resources.Select(r => $"{r.Id:X}")));
                w.WriteLine();
                _trace.Dump(w, 300);
            }

            System.Console.Error.WriteLine($"rapport d'arret : {Path.GetFullPath(chemin)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Console.Error.WriteLine($"rapport d'arret impossible : {e.Message}");
        }
    }
    private readonly Stack<short> _indexStack = new();
    private ushort _seed;

    // -- etat moteur (les globaux ss:[...] de START.EXE) ----------------------
    private int _taskIndex;             // ss:[0B02] — index de la tache courante
    private int _freeObjectHead;        // ss:[0BDE] — tete de la liste libre d'objets
    private int _objectCount;           // ss:[0BDC]
    private int _recordFreeHead;        // ss:[0BEC] — noeuds d'affichage libres (38 o)
    private int _recordZone;            // segment ss:[0BE2], a plat
    private int _rootContext;           // ss:[0BF6] — contexte de l'objet racine
    private short _scrollX, _scrollY;   // ss:[0B98] / ss:[0B9A] — cible de l'op 7F
    private byte _consoleMode;          // ss:[0BAC] — la présentation du texte
    private byte _consoleX, _consoleY;  // ss:[0BC0] / ss:[0BC1] — le curseur
    private byte _traceEncre;           // ss:[0B9C] — `cink`
    private byte _traceMode;            // ss:[0B9D] — `cpmode`
    private byte _traceFond;            // ss:[0B9F] — `cpaper`
    private readonly List<ushort> _queryResults = [];   // table ss:1E7E de l'op 5A
    /// <summary>
    /// La table jumelle <c>ss:[1F7E]</c> — les valeurs, en regard des entrées.
    /// </summary>
    /// <remarks>
    /// Elle n'est PAS vidée entre deux requêtes, parce que la vraie est de la
    /// mémoire : <c>IMG:50E5</c> y relit une case qu'aucune requête n'a écrite
    /// depuis longtemps, et ce n'est pas un accident isolé mais le
    /// comportement de `cfindmat`. Une liste vidée à chaque fois rendrait zéro
    /// là où le jeu rend la valeur d'avant.
    /// </remarks>
    private readonly List<short> _queryValues = [];
    private int _queryPos;              // ss:[0C80] — le curseur, en pas de deux octets
    private bool _queryAll;             // ss:[0C96] — pose par op_67, consomme par la requete
    private short _formeCourante;       // ss:[0B20] — ecrit par les seules formes en octets
    private ushort _valeurContact;      // ss:[0C7E] — le masque de la forme touchee
    private ushort _masqueContact;      // ss:[0C74] — mot pour la famille du contact,
                                        //             OCTET SEUL pour `cfindmat`
    private bool _modeVue;              // ss:[0C76] — 0 : la distance seule ; 1 : le cône
    private uint _portee2;              // ss:[0C78]:[0C7A] — la portée au carré, 32 bits
    private ushort _cone;               // ss:[0C7C] — la demi-ouverture du cône
    private int _candidatsContact;      // diagnostic : entites passees au crible

    /// <summary>
    /// <c>ss:[0C5A]</c> — le SECOND accumulateur de chaîne. Le décodeur en a
    /// deux, et <c>IMG:69B8</c> les échange avant de décoder : c'est ainsi que
    /// les comparaisons ont leurs deux opérandes sous la main.
    /// </summary>
    private string _chaineB = "";

    /// <summary>
    /// La pile de chaînes du décodeur — le même tampon descendant que
    /// <see cref="_indexStack"/> (<c>bx</c>, parti de <c>0x277C</c>), où
    /// <c>IMG:702D</c> empile et <c>IMG:704C</c>/<c>IMG:707F</c> dépilent.
    /// </summary>
    /// <remarks>
    /// L'original n'a qu'un tampon d'octets : les mots et les chaînes s'y
    /// mélangent. Deux piles typées donnent le même résultat tant que chaque
    /// dépilement retrouve ce que le même code a empilé — ce qui est le cas de
    /// tous les appariements lus (mode <c>40</c> pour les mots, mode <c>96</c>
    /// pour les chaînes). Un dépilement croisé divergerait ; il serait déjà un
    /// défaut du script.
    /// </remarks>
    private readonly Stack<string> _pileChaines = new();

    private readonly int[] _modesVus = new int[256];

    /// <summary>
    /// Combien de fois chaque octet de mode a été franchi. Le pendant, pour la
    /// table des modes, du recensement d'opcodes : c'est la seule preuve qu'un
    /// mode fait ce qu'on croit, plutôt que d'avoir seulement été lu.
    /// </summary>
    public IReadOnlyList<int> ModesVus => _modesVus;

    /// <summary>
    /// <c>cs:[5D0C]</c>..<c>cs:[5D1A]</c> — les huit mots du champ d'étoiles,
    /// posés par <c>cbackstar</c> (six, puis le huitième remis à zéro) et par
    /// <c>cstarring</c> (les huit). Rien ne les relit encore : le rendu 3D
    /// n'existe pas. Ils sont ici pour que l'état soit juste le jour où il
    /// arrivera, et pour que ces deux opcodes cessent d'être au repli.
    /// </summary>
    private readonly short[] _etoiles = new short[8];

    /// <summary>
    /// <c>ss:[1DA5]</c> et <c>ss:[1DB3]</c>..<c>ss:[1DBB]</c> — le fond de
    /// scène de <c>cscback</c>. Même réserve que <see cref="_etoiles"/>.
    /// </summary>
    private byte _fondScene;
    private readonly short[] _fondSceneParams = new short[5];
    private int _chaineContact, _formesContact;   // diagnostic : et pourquoi les autres tombent

    private Machine(VmMemory memory, MainImage layout, Trace trace)
    {
        Memory = memory;
        Layout = layout;
        _trace = trace;
    }

    /// <summary>
    /// Le registre <c>dx</c> de la VM : la valeur du dernier opérande évalué.
    /// <b>Persistant d'une instruction à l'autre</b> — les branchements <c>12</c>–<c>17</c>
    /// le testent, les opérateurs binaires s'en servent comme opérande gauche.
    /// </summary>
    public short Dx { get; private set; }

    /// <summary>
    /// Le registre <c>cx</c> : l'avant-dernière valeur. <c>IMG:69A9</c> fait
    /// <c>mov cx, dx</c> avant chaque évaluation ; les branchements <c>18</c>–<c>1D</c>
    /// comparent <c>dx</c> à <c>cx</c>.
    /// </summary>
    public short Cx { get; private set; }

    /// <summary>La dernière chaîne décodée (modes <c>04</c>, <c>0A</c>…).</summary>
    public string LastString { get; private set; } = "";

    /// <summary>Répertoire des fichiers du jeu, pour le mode <c>9C</c> et les lectures.</summary>
    public string? GameDirectory
    {
        get => _gameDirectory;
        set
        {
            _gameDirectory = value;

            // IMG:14CA6 / IMG:14D27 : c'est START.STP qui fixe la disposition du
            // clavier et l'appareil sonore. Le lire ici, et non a l'amorcage,
            // parce que le repertoire du jeu n'est connu qu'ensuite.
            Reglages = Reglages.Charger(value);
            Clavier = new Clavier(Reglages.Clavier);
            // L'appareil par defaut est la SOUND BLASTER, et c'est un choix,
            // pas une lecture : ce jeu-ci est installe en `SA`, donc en AdLib.
            // La difference s'entend — l'AdLib ne dispose que du registre de
            // niveau de l'OPL, soit six bits, quand la Sound Blaster sort huit
            // bits pleins par DMA. Les deux pilotes restent portes, et
            // ISHAR_SON=I|A|B|N choisit ; `S` suit ce que demande START.STP.
            Son.Appareil = Environment.GetEnvironmentVariable("ISHAR_SON") switch
            {
                "I" => Sonorisation.HautParleur,
                "A" => Sonorisation.Adlib,
                "B" => Sonorisation.SoundBlaster,
                "N" => Sonorisation.Aucun,
                "S" => Reglages.Son,
                _ => Sonorisation.SoundBlaster,
            };

            _trace.Note(Son.Appareil == Reglages.Son
                ? Reglages.Decrire()
                : $"{Reglages.Decrire()} — rendu en {Son.Appareil}");
        }
    }

    private string? _gameDirectory;

    /// <summary>
    /// Dernière touche pressée — <c>cs:[0x318]</c>, posée par le gestionnaire
    /// d'<c>INT 09h</c> et lue par le mode <c>6A</c> (<c>IMG:1424</c>).
    /// </summary>
    public Clavier Clavier { get; private set; } = new();

    /// <summary>La partie sonore — l'appareil vient de <c>START.STP</c>.</summary>
    public Son Son { get; } = new();

    /// <summary>Les réglages d'installation, lus dans <c>START.STP</c>.</summary>
    public Reglages Reglages { get; private set; } = Reglages.Defaut;

    /// <summary>
    /// Lecture bloquante d'une touche, que l'hôte fournit — <c>IMG:143C</c>
    /// tourne en rond jusqu'à ce qu'une touche vienne, puis jusqu'à ce qu'elle
    /// soit relâchée. Sans hôte, le mode rend zéro plutôt que de figer la VM.
    /// </summary>
    public Func<byte>? AttendreTouche { get; set; }

    /// <summary>
    /// <c>ss:[0CA3]</c> — la case testee par <c>cmouson</c> (<c>IMG:6613</c>) :
    /// le gestionnaire ne continue que si elle vaut ZERO. Elle marque donc
    /// l'absence de souris, et cette propriete en porte l'inverse, pour se lire.
    /// </summary>
    public bool SourisPresente { get; set; } = true;

    /// <summary>
    /// <c>ss:[0CB1]</c> — le pointeur est-il affiche ? <c>cmouson</c> le pose,
    /// <c>cmousoff</c> l'efface.
    /// </summary>
    public bool PointeurVisible { get; private set; }

    /// <summary><c>ISHAR_POINTEUR=1</c> — dit chaque ordre recu par le pointeur.</summary>
    private readonly bool _espionPointeur =
        Environment.GetEnvironmentVariable("ISHAR_POINTEUR") == "1";

    /// <summary><c>ISHAR_TACHES=1</c> — dit chaque tache executee et son nombre de pas.</summary>
    private readonly bool _espionTaches =
        Environment.GetEnvironmentVariable("ISHAR_TACHES") == "1";

    /// <summary><c>ISHAR_ENR=1</c> — dit chaque enregistrement alloue ou reutilise.</summary>
    private readonly bool _espionEnr =
        Environment.GetEnvironmentVariable("ISHAR_ENR") == "1";

    /// <summary><c>ISHAR_OCTETS=1</c> — joint a chaque `ceval` ses octets bruts.</summary>
    private readonly bool _octetsExpression =
        Environment.GetEnvironmentVariable("ISHAR_OCTETS") == "1";

    /// <summary>
    /// <c>ss:[0CB2]</c> — le pointeur demande a etre redessine au prochain tour.
    /// </summary>
    public bool PointeurARedessiner { get; private set; }

    /// <summary>
    /// L'adresse du bloc que <c>cdefmouse</c> a designe comme dessin du
    /// pointeur, ou <c>null</c> tant qu'aucun ne l'a ete.
    /// </summary>
    public int? PointeurBloc { get; private set; }

    /// <summary>
    /// L'état de la souris — <c>cs:[11BD]</c>, <c>cs:[11BF]</c>, <c>cs:[11C1]</c>,
    /// tenus par le gestionnaire d'interruption et lus par <c>op_86</c>.
    /// </summary>
    public short MouseX { get; set; }

    /// <inheritdoc cref="MouseX"/>
    public short MouseY { get; set; }

    private short _boutons, _clicsLatents;

    /// <summary>
    /// Les boutons de la souris, masque du pilote INT 33h : 1 gauche,
    /// 2 droit, 4 milieu.
    /// </summary>
    /// <remarks>
    /// <para>
    /// L'affectation MÉMORISE les bits qui viennent de s'allumer, et
    /// <c>op_86</c> les consomme. Sans cela un clic se perd : la boucle de la
    /// vue draine <b>tous</b> les évènements SDL en attente avant de faire
    /// tourner le moindre tic, donc un appui suivi de son relâchement dans le
    /// même lot laisse le masque à zéro et la VM ne voit jamais rien passer.
    /// </para>
    /// <para>
    /// L'original n'avait pas ce problème : le gestionnaire d'INT 33h
    /// s'exécutait <b>entre</b> les instructions du jeu, à une granularité bien
    /// plus fine que l'image. Le second interprète résout la même difficulté de
    /// la même façon — <c>sys_consume_mouse</c> rend <c>lb || lb_clicked</c>,
    /// c'est-à-dire l'état courant OU un clic survenu depuis la dernière
    /// lecture.
    /// </para>
    /// <para>
    /// C'est ce qui empêchait de ramasser un objet : le clic tombait entre deux
    /// tics et le script ne le voyait pas. Un clic assez long finissait par
    /// passer, ce qui rendait la panne intermittente — et donc trompeuse.
    /// </para>
    /// </remarks>
    public short MouseButtons
    {
        get => _boutons;
        set
        {
            _clicsLatents |= (short)(value & ~_boutons);
            _boutons = value;
        }
    }

    /// <summary>
    /// L'état des boutons pour <c>op_86</c> : le courant plus les clics
    /// mémorisés, qui sont consommés par la lecture.
    /// </summary>
    private short ConsommerBoutons()
    {
        if (!_memoriserClics)
            return _boutons;

        var vu = (short)(_boutons | _clicsLatents);
        _clicsLatents = 0;
        return vu;
    }

    /// <summary><c>ISHAR_CLIC_MEMO=0</c> — rend la lecture des boutons crue.</summary>
    private readonly bool _memoriserClics =
        Environment.GetEnvironmentVariable("ISHAR_CLIC_MEMO") != "0";

    /// <summary>Dernière palette ST 16 couleurs chargée par <c>op_BC</c> (32 octets).</summary>
    public byte[]? PaletteSt { get; private set; }

    /// <summary>Dernière palette VGA 256 couleurs chargée par <c>op_BE</c>/<c>op_E6</c> (768 octets).</summary>
    public byte[]? PaletteVga => _palette;

    /// <summary>
    /// <c>ss:[0CB8]</c> — la palette vivante a changé et doit repartir au DAC.
    /// </summary>
    /// <remarks>
    /// L'original la pousse depuis l'interruption de retour de balayage
    /// (<c>IMG:F7F2</c>), pour qu'aucune image ne montre une palette à moitié
    /// installée. Ici la fenêtre relit la palette à chaque image, et ce drapeau
    /// ne sert qu'au diagnostic — mais il dit si un fondu est encore en cours.
    /// </remarks>
    public bool PaletteSale { get; private set; }

    // ss:[0E43] la palette VIVANTE — celle que le DAC reçoit ; ss:[1443] la
    // palette VISÉE — celle que les opcodes construisent. Les deux étaient
    // confondues, ce qui rendait tout fondu instantané par construction.
    private byte[]? _palette;
    private byte[]? _paletteCible;                  // ss:[1443]
    private readonly byte[][] _paletteGardee =      // ss:[1763] et ss:[1A63]
        [new byte[768], new byte[768]];

    private byte _fonduPas = 1;         // ss:[0CBE] — niveaux DAC par étape
    private byte _fonduEtapes;          // ss:[0CBB] — nombre d'étapes
    private sbyte _fonduRecharge;       // ss:[0CBC] — tics par étape
    private sbyte _fonduRestant;        // ss:[0CBD] — décompte courant

    /// <summary>En-tête d'un bloc-palette 0xFE variante 0xFF, avant les 768 octets RGB.</summary>
    private const int PaletteHeader = 4;

    // Position et priorite du prochain sprite — ss:[0C02], [0C04], [0C06],
    // [0C0E]. op_48/op_49 les posent depuis leurs operandes, op_BF depuis les
    // siennes ; op_B9 s'en sert comme curseur de texte et les fait avancer.
    private short _spawnX, _spawnY, _spawnZ, _spawnPrio;

    // La police, posee par op_BA (IMG:296B) : ss:[0BA8], [0BA0], [0BA2],
    // [0BA4], [0BA6].
    private short _fontFirstChar, _fontFirstBlock, _fontCount;
    private byte _fontAdvanceX, _fontAdvanceY;

    /// <summary>Les chaînes imprimées par <c>op_B9</c>, dans l'ordre.</summary>
    public List<string> Texts { get; } = [];

    /// <summary>
    /// <c>IMG:2B93</c> — imprime une chaîne. Le moteur n'a pas de moteur de
    /// texte : chaque caractère est <b>une entité sprite de plus</b>, prise
    /// dans la table de blocs du contexte racine.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Le code du caractère moins <c>ss:[0BA8]</c> donne un rang ; hors de
    /// <c>[0, ss:[0BA6]]</c> il vaut espace. Sinon le rang plus
    /// <c>ss:[0BA0]</c> est un <b>indice de bloc</b>, et <c>IMG:2BD3</c>
    /// appelle le corps de création d'entité — le même que <c>op_49</c>.
    /// </para>
    /// <para>
    /// Trois drapeaux accompagnent l'appel : <c>ss:[0C15] = 1</c> fait résoudre
    /// le bloc dans la table de la <b>racine</b> (là où sont les glyphes) et
    /// non dans celle de la tâche ; <c>ss:[0C14] = 1</c> force l'allocation
    /// d'un enregistrement neuf ; <c>ss:[0C12] = 0</c> annule le miroir.
    /// </para>
    /// <para>
    /// Le curseur avance dans les mêmes globales que le spawn : <c>x</c> de
    /// <c>ss:[0BA2]</c> par caractère, retour chariot à <c>x = 0</c>, et le saut
    /// de ligne <b>retranche</b> <c>ss:[0BA4]</c> de <c>z</c> — qui compte vers
    /// le haut, donc le texte descend.
    /// </para>
    /// </remarks>
    private int PrintString(string s)
    {
        if (_fontFirstBlock < 0)                          // IMG:2BA2 : police éteinte
            return 0;

        var glyphes = 0;
        foreach (var c in s)
        {
            switch (c)
            {
                case '\r':
                    _spawnX = 0;                          // IMG:2BE6
                    continue;
                case '\n':
                    _spawnZ -= _fontAdvanceY;             // IMG:2BEF
                    continue;
            }

            var rang = c - _fontFirstChar;
            if (c != ' ' && rang >= 0 && rang < _fontCount)
            {
                var wasRoot = _useRootBlocks;
                var wasForced = _forceNewRecord;
                _useRootBlocks = true;                    // IMG:2BC1 — ss:[0C15]
                _forceNewRecord = true;                   // IMG:2BCD — ss:[0C14]
                glyphes += SpawnEntity(_spawnX, _spawnY, _spawnZ,
                    (short)(rang + _fontFirstBlock), _spawnPrio, false);
                _useRootBlocks = wasRoot;
                _forceNewRecord = wasForced;
            }

            _spawnX += _fontAdvanceX;                     // IMG:2BD6
        }

        return glyphes;
    }

    /// <summary>Les lignes que la console de texte a reçues, dans l'ordre.</summary>
    public List<string> Console { get; } = [];

    /// <summary>
    /// Les pixels que <c>cplot</c> a posés et que la vue n'a pas encore tracés.
    /// </summary>
    /// <remarks>
    /// L'original écrit directement dans la mémoire vidéo (<c>INT 10h AH=0Ch</c>).
    /// La machine, ici, n'a pas de tampon d'écran : elle dépose, la fenêtre
    /// ramasse. Du dessin vectoriel, le portage PC n'a gardé que ce tracé-là et
    /// <c>cboxf</c> ; <c>cdraw</c> (7A) et <c>cbox</c> (7B) sont bien vides.
    /// </remarks>
    public List<(short X, short Y, byte Couleur, bool OuExclusif)> PixelsPoses { get; } = [];

    /// <summary>
    /// Les rectangles pleins que <c>cboxf</c> a posés et que la vue n'a pas
    /// encore tracés.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>cboxf</c> (<c>IMG:64D0</c>) ne passe PAS par la liste d'affichage. Il
    /// remplit l'enregistrement d'indice ZÉRO — celui sur lequel se termine la
    /// chaîne, donc que la passe d'affichage ne visite jamais — puis appelle le
    /// pilote sur-le-champ (<c>lcall 0E97:0008</c> et <c>0E97:0010</c>). C'est
    /// un tracé immédiat, comme <c>cplot</c>.
    /// </para>
    /// <para>
    /// L'enregistrement pointe sur un descripteur gravé en <c>ss:0x0B60</c> —
    /// une ENTRÉE, dont le déplacement de quatre octets mène à un en-tête de
    /// lutin de type <c>0x01</c>, le rectangle plein de
    /// <see cref="SpriteDuBloc"/>. `cboxf` en écrit exactement trois champs :
    /// la couleur en <c>+1</c> (<c>ss:[0B65]</c>), la largeur en <c>+2</c>
    /// (<c>ss:[0B66]</c>) et la hauteur en <c>+4</c> (<c>ss:[0B68]</c>) — et
    /// ces trois-là, moins un chacun, sont bien la disposition d'un type
    /// <c>0x01</c>. Aucune instruction du binaire n'écrit le type ni le
    /// déplacement : ils sont dans l'image statique du segment de données.
    /// </para>
    /// <para>
    /// Les dimensions rangées ici sont celles du TRACÉ, un de plus que ce que
    /// le descripteur porte.
    /// </para>
    /// </remarks>
    public List<(short X, short Y, short Largeur, short Hauteur, byte Couleur)>
        RectanglesPoses { get; } = [];

    /// <summary>
    /// Une ligne vers la console DOS. Elle n'a pas d'écran ici — le jeu tourne
    /// en mode graphique — mais on garde la trace de ce qui y passe.
    /// </summary>
    private void Console_(string ligne)
    {
        Console.Add(ligne);
        if (Environment.GetEnvironmentVariable("ISHAR_CONSOLE") is { Length: > 0 })
            System.Console.Error.WriteLine($"console : {ligne}");
    }

    /// <summary>
    /// <c>IMG:29D3</c> / <c>IMG:2A0D</c> — une ligne saisie au clavier, jusqu'à
    /// Entrée. Le retour arrière efface le dernier caractère ; la variante
    /// numérique n'accepte que les chiffres et le signe moins.
    /// </summary>
    /// <remarks>
    /// La boucle d'origine bloque toute la machine, et celle-ci aussi : c'est
    /// <see cref="AttendreTouche"/> qui rend la main à la fenêtre entre deux
    /// touches. Sans rappel installé — dans le banc d'essai sans écran — elle
    /// rend la chaîne vide plutôt que de tourner sans fin.
    /// </remarks>
    private string LireLigne(bool numerique)
    {
        if (AttendreTouche is null)
            return string.Empty;

        var accu = new System.Text.StringBuilder();
        for (var garde = 0; garde < 256; garde++)
        {
            var c = AttendreTouche();
            Clavier.Vider();
            if (c == 0x0D)                                // IMG:29DB — Entrée
                break;
            if (c == 8)                                   // IMG:29DF — retour arrière
            {
                if (accu.Length > 0)
                    accu.Length--;
                continue;
            }

            // IMG:2A1D — la saisie numérique filtre : `-`, puis `0`..`9`.
            if (numerique && c != 0x2D && c is < 0x30 or > 0x39)
                continue;

            accu.Append((char)c);
        }

        return accu.ToString();
    }

    /// <summary>
    /// Un fichier du répertoire de jeu, retrouvé sans égard à la casse — DOS
    /// n'en faisait pas, et les noms du disque d'origine sont en capitales.
    /// Un chemin absolu ou un nom précédé d'une lettre de lecteur est ramené à
    /// son nom de fichier : tout tient dans un répertoire.
    /// </summary>
    public string? FindGameFile(string name)
    {
        if (NomCourt(name) is not { } court)
            return null;

        // Le répertoire des sauvegardes passe EN PREMIER : une partie enregistrée
        // doit se relire, et les fichiers d'origine ne doivent jamais être
        // touchés. Voir <see cref="RepertoireSauvegardes"/>.
        foreach (var rep in new[] { RepertoireSauvegardes, GameDirectory })
        {
            if (rep is null || !Directory.Exists(rep))
                continue;

            var trouve = Directory.EnumerateFiles(rep).FirstOrDefault(
                f => string.Equals(Path.GetFileName(f), court, StringComparison.OrdinalIgnoreCase));
            if (trouve is not null)
                return trouve;
        }

        return null;
    }

    /// <summary>
    /// Ne garde d'un chemin MS-DOS que son nom de fichier : la lettre de
    /// lecteur et les répertoires sont jetés.
    /// </summary>
    private static string? NomCourt(string name)
    {
        if (name.Length == 0)
            return null;

        var court = name.Replace('\\', '/');
        var barre = court.LastIndexOf('/');
        if (barre >= 0)
            court = court[(barre + 1)..];
        if (court.Length > 1 && court[1] == ':')
            court = court[2..];
        return court.Length == 0 ? null : court;
    }

    /// <summary>
    /// Où la machine ÉCRIT — jamais le répertoire des données d'origine.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `cfcreat` (72), `cfdel` (73) et `cfwritei` (76) sont les seuls opcodes
    /// qui créent et effacent des fichiers : ce sont les sauvegardes. Le jeu
    /// MS-DOS les posait à côté de <c>START.EXE</c> ; ici elles vont dans un
    /// répertoire à part, pour qu'un script égaré ne puisse pas écraser un
    /// fichier de Silmarils.
    /// </para>
    /// <para>
    /// Par défaut <c>&lt;répertoire du jeu&gt;/../sauvegardes</c> — donc, dans
    /// l'arborescence courante, <c>master/sauvegardes</c> — et
    /// <c>ISHAR_SAUVEGARDES</c> le déplace. Il est créé à la première écriture,
    /// pas avant.
    /// </para>
    /// <para>
    /// Il tombe ainsi sous la même exclusion que le reste de <c>master/</c>,
    /// qui porte des données de Silmarils et n'a pas à être versionné. C'est
    /// voulu : une partie enregistrée n'a pas plus à l'être.
    /// </para>
    /// </remarks>
    public string? RepertoireSauvegardes
    {
        get
        {
            if (_sauvegardes is not null)
                return _sauvegardes;
            if (Environment.GetEnvironmentVariable("ISHAR_SAUVEGARDES") is { Length: > 0 } v)
                return _sauvegardes = v;
            if (GameDirectory is null)
                return null;

            var parent = Path.GetDirectoryName(Path.GetFullPath(GameDirectory));
            return _sauvegardes = Path.Combine(parent ?? GameDirectory, "sauvegardes");
        }
        set => _sauvegardes = value;
    }

    private string? _sauvegardes;

    /// <summary>
    /// Le chemin d'écriture pour <paramref name="nom"/>, toujours dans le
    /// répertoire des sauvegardes, qu'il crée au besoin. Rend <c>null</c> si on
    /// ne sait pas où écrire.
    /// </summary>
    private string? CheminEcriture(string nom)
    {
        if (RepertoireSauvegardes is not { } rep || NomCourt(nom) is not { } court)
            return null;

        Directory.CreateDirectory(rep);
        return Path.Combine(rep, court);
    }

    /// <summary>
    /// La place libre du répertoire de jeu, en kilo-octets — la réponse à
    /// <c>INT 21h AH=36h</c> telle que <c>IMG:1584</c> la met en forme, plafonnée
    /// à 32000 comme <c>IMG:1596</c>.
    /// </summary>
    private int DiskFreeKb()
    {
        try
        {
            if (GameDirectory is not null)
                return (int)Math.Min(32000L, new DriveInfo(
                    Path.GetPathRoot(Path.GetFullPath(GameDirectory))!).AvailableFreeSpace / 1000);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Pas de volume interrogeable : on repond le plafond.
        }

        return 32000;
    }

    /// <summary>L'image mémoire.</summary>
    public VmMemory Memory { get; }

    /// <summary>La disposition calculée depuis l'en-tête de 22 octets.</summary>
    public MainImage Layout { get; }

    /// <summary>Compteur de programme du bytecode — le registre <c>si</c> de la VM.</summary>
    public int Pc { get; private set; }

    /// <summary>Contexte d'exécution courant — le registre <c>bp</c>, pointant la fin de l'enregistrement.</summary>
    public int Context { get; private set; }

    /// <summary>
    /// Construit l'image et applique les deux initialisations lues dans le chargeur.
    /// </summary>
    /// <param name="mainIo">Le fichier <c>MAIN.IO</c> complet, en-tête compris.</param>
    /// <param name="trace">Journal d'exécution.</param>
    public static Machine Boot(ReadOnlySpan<byte> mainIo, Trace trace)
    {
        var layout = MainImage.From(mainIo);
        // La disposition réclame 854 272 octets (mots 2 et 3 de l'en-tête), et
        // c'est ce que le programme d'origine s'alloue. Mais lui RÉCUPÈRE la
        // place : `cunload` et la fin de tâche compactent le tas (IMG:837D,
        // IMG:803B) — ils déplacent ce qui est au-dessus et corrigent les
        // contextes — c'est `Compacter`, porté depuis. La borne reste : un
        // segment de tâche tient sur seize bits.
        //
        // Le jeu charge une vingtaine de ressources en réutilisant sans cesse
        // les mêmes adresses ; sans compactage il épuise le tas au huitième
        // chargement, et `cload` sort de l'image — c'est là que l'exécution
        // s'arrêtait, sur `intmais.IO`.
        //
        // On lui donne donc le tas le plus large POSSIBLE, et cette limite-là
        // n'est pas un choix : une tâche retient le segment de son code sur
        // SEIZE BITS (`bp-6`, écrit par IMG:08268), et un segment vaut seize
        // octets. Au-delà de <b>un mégaoctet</b> l'adresse ne tient plus, le
        // champ tronque, et la tâche repart au hasard — essayé à 8 Mo, les
        // scripts de paysage naissaient avec un compteur de programme dans les
        // décombres de `LOGO.IO`.
        //
        // C'est exactement la contrainte qui a rendu le compactage nécessaire
        // dans l'original. Le palliatif ne fait que repousser le mur ; le vrai
        // correctif reste IMG:837D / IMG:803B.
        const int limiteSegment = 0x10000 * MainImage.Paragraph;   // 1 Mo
        var memory = new VmMemory(Math.Max(layout.TotalSize, limiteSegment - MainImage.Paragraph),
                                  instrumented: true);
        var m = new Machine(memory, layout, trace);

        // IMG:07801 — la charge utile est décompressée en ds:0000, avec
        // ds = base + ScriptParagraphs (IMG:07760).
        var payload = IoArchive.Load(mainIo).Data;
        memory.Write(layout.ScriptOffset, payload);
        m._payloadLength = payload.Length;
        trace.Note($"charge utile : {payload.Length} octets a l'offset {layout.ScriptOffset:X5}");

        m.InitObjectTable();
        m.InitContexts();
        m.CreateRootObject();
        return m;
    }

    /// <summary>
    /// <c>IMG:0813C</c> — chaîne les entrées de la table d'objets en liste libre.
    /// </summary>
    /// <remarks>
    /// <code>
    /// 08141  di = ss:[0BD2]        ; base de la table
    /// 0814B  bx += 6               ; pas d'une entree
    /// 08151  es:[si-2] = bx        ; chaine l'entree precedente sur la suivante
    /// </code>
    /// </remarks>
    private void InitObjectTable()
    {
        // IMG:0814B..08166 — chaine k -> k+1 par le champ +4, et met a zero les
        // champs +0 et +2 de chaque entree.
        var basePtr = Layout.ObjectTableOffset;
        for (var i = 0; i < Layout.ObjectCount; i++)
        {
            Memory.WriteWord(basePtr + i * ObjectEntrySize, 0);
            Memory.WriteWord(basePtr + i * ObjectEntrySize + 2, 0);
            var next = (i + 1) * ObjectEntrySize;
            Memory.WriteWord(basePtr + i * ObjectEntrySize + 4,
                (ushort)(i + 1 < Layout.ObjectCount ? next : 0));
        }

        // IMG:08168..08175 — l'entree 0 est detachee (fin de la liste ACTIVE),
        // la liste libre commence a l'entree 1.
        Memory.WriteWord(basePtr + 4, 0);
        _objectCount = 1;                     // ss:[0BDC]
        _freeObjectHead = ObjectEntrySize;    // ss:[0BDE] = 6

        _trace.Note($"table d'objets : {Layout.ObjectCount} entrees a {basePtr:X5}, "
                    + $"entree 0 active, liste libre depuis l'entree 1");
    }

    /// <summary>
    /// <c>IMG:0785F</c> — la zone des nœuds d'affichage : trois enregistrements
    /// particuliers puis la liste libre, chaînée par le champ <c>+4</c>.
    /// </summary>
    /// <remarks>
    /// La zone est le segment <c>ss:[0BE2]</c>, calculé par <c>IMG:0773A</c> :
    /// la base plus <see cref="MainImage.StateParagraphs"/> paragraphes. Sa taille
    /// utile va jusqu'au bytecode — soit <c>(mot6 + 3)</c> enregistrements de 38
    /// octets. La boucle d'origine chaîne au-delà (jusqu'au bord du segment),
    /// zone ensuite écrasée par la décompression : on chaîne la partie utile.
    /// </remarks>
    private void InitContexts()
    {
        _recordZone = Layout.StateParagraphs * MainImage.Paragraph;
        var z = _recordZone;

        // rec 1 (ss:[0BEE] = zone+2) : le rectangle de decoupe de l'affichage.
        Memory.WriteWord(z + 2 + 0x0C, 0);
        Memory.WriteWord(z + 2 + 0x0E, 0);
        Memory.WriteWord(z + 2 + 0x16, 0x13F);          // 319
        Memory.WriteWord(z + 2 + 0x18, 0xC7);           // 199
        // rec 2 (ss:[1DA9]) : octet +1 a zero.
        Memory.WriteByte(z + 2 + RecordSize + 1, 0);
        // rec 3 (ss:[0CAE]) : sentinelle 0xFE.
        var r3 = z + 2 + 2 * RecordSize;
        Memory.WriteWord(r3 + 0x0C, 0);
        Memory.WriteWord(r3 + 0x0E, 0);
        Memory.WriteByte(r3, 0xFE);

        // liste libre : du 4e enregistrement jusqu'au bytecode.
        var first = z + 2 + 3 * RecordSize;
        var limit = Layout.ScriptOffset - RecordSize;
        _recordFreeHead = first;
        _recordsDebut = z;
        _recordsFin = Layout.ScriptOffset;

        // Le guet : qui ecrit dans le `+4` d'un enregistrement une valeur qui
        // n'en est pas un ? La pile d'appel repond ; le guet se tait ensuite.
        if (Environment.GetEnvironmentVariable("ISHAR_GUET") == "1")
            Memory.Guet = (a, v) =>
            {
                if (a < _recordsDebut || a >= _recordsFin || v == 0)
                    return;
                if ((a - _recordsDebut - 2) % RecordSize != 4)
                    return;
                if (v >= _recordsDebut && v < _recordsFin)
                    return;

                Memory.Guet = null;
                System.Console.Error.WriteLine(
                    $"GUET tic {Tick} : ecriture de {v:X5} dans {a:X5} (+4 d'un enregistrement)"
                    + $"\n  dernier contexte : alloc {_dernierContexte.Alloc:X5}, "
                    + $"pile {_dernierContexte.Pile:X5}, bp {_dernierContexte.Bp:X5} ; "
                    + $"reservoir [{_recordsDebut:X5}..{_recordsFin:X5}]"
                    + $"\n{Environment.StackTrace}");
            };
        for (var r = first; r <= limit; r += RecordSize)
            Memory.WriteWord(r + 4, (ushort)(r + RecordSize <= limit ? r + RecordSize : 0));

        var count = (limit - first) / RecordSize + 1;
        _trace.Note($"noeuds d'affichage : zone {z:X5}, {count} libres "
                    + $"(mot6 + 3 = {Layout.RecordCount + 3})");
    }

    /// <summary>
    /// <c>IMG:08268</c> — crée l'objet racine (objet 0) depuis le descripteur situé
    /// au <b>début de la charge utile</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Appelé par la fin du chemin « variante 0 » : <c>IMG:0783C</c> met
    /// <c>ss:[0B06] = 0</c> (l'index du nouvel objet) puis <c>call 8268</c>, avec
    /// <c>ds:dx</c> pointant la charge utile décompressée. <c>si = dx</c> : le
    /// descripteur est à l'offset 0.
    /// </para>
    /// <para>
    /// Champs du descripteur, lus dans le désassemblage :
    /// </para>
    /// <code>
    /// [0]    identifiant           -> bp-0x10
    /// [2]    PC initial = 2 + [2]  -> bp-8 (pointeur lointain)
    /// [5]    octet                 -> bp-0x2E
    /// [0x12] taille avant pile     : bp = allocation + [0x12] + [0x16] + 0x34
    /// [0x14] taille totale allouée : mise à zéro, avance l'allocateur
    /// [0x16] taille de pile
    /// </code>
    /// <para>
    /// <b>C'est ici que tombe le point d'entrée que le §14 cherchait</b> : le champ
    /// <c>+2</c> du descripteur, jamais essayé — le §14 testait <c>+6</c> et
    /// <c>+0x0A</c>, qui sont les gestionnaires secondaires de l'ordonnanceur.
    /// </para>
    /// </remarks>
    private void CreateRootObject()
    {
        var bp = CreateObjectFrom(Layout.ScriptOffset, 0, Layout.ObjectTableEnd);
        _rootContext = bp;                                    // ss:[0BF6] (IMG:0784C)

        // IMG:08182 (queue variante 0) : le script principal est enregistre comme
        // ressource 0 et l'adresse de chargement avance au paragraphe suivant.
        _resources.Add((Memory.ReadWord(Layout.ScriptOffset), Layout.ScriptOffset,
            (_payloadLength + 15) & ~15));
        _loadPtr = Layout.ScriptOffset + ((_payloadLength + 15) & ~15);
    }

    /// <summary>
    /// <c>IMG:08268</c> — crée un objet depuis un descripteur de ressource :
    /// contexte, pile, champs, inscription dans la table d'objets.
    /// </summary>
    private int CreateObjectFrom(int basePtr, int tableEntry, int allocBase = -1)
    {
        Memory.Context = $"creation d'objet (IMG:08268), entree {tableEntry}";

        ushort Desc(int o) => Memory.ReadWord(basePtr + o);

        // IMG:0826E..0827E — bp = allocation + [0x12] + [0x16] + 0x34.
        //
        // Le bloc entier va de l'allocation au sommet de la zone : pile,
        // en-tete de 0x34, puis les [0x14] octets mis a zero plus bas. C'est
        // cette longueur-la qu'une tache morte rend, et celle qu'on redemande.
        var besoin = Desc(0x12) + Desc(0x16) + 0x34 + Desc(0x14);
        var reutilise = false;
        int alloc;
        if (allocBase >= 0)
            alloc = allocBase;                                // la racine, imposee
        else if (TrouverLibre(besoin, out var libre))
            (alloc, reutilise) = (libre, true);
        else
            alloc = _allocPtr;                                // ss:[0BD8]

        var stackBase = alloc + Desc(0x12);                   // ss:[0B0C]
        var bp = stackBase + Desc(0x16) + 0x34;
        _dernierContexte = (alloc, stackBase, bp);

        // Le contexte empiete-t-il sur le reservoir d'enregistrements ?
        //
        // L'allocateur d'origine avance et ne recule jamais (`ss:[0BD8]`) :
        // l'original reprend la place en redescendant la zone des taches
        // (`IMG:083DC`/`IMG:083DE`). Cette passe-la n'est PAS portee — la
        // liste libre de `_contextesLibres` la remplace, et `ISHAR_TAS=0` la
        // debranche pour rejouer la panne. Le compactage du TAS DES
        // RESSOURCES (`IMG:07EE3`, `Compacter`) est porte, mais il joue plus
        // haut, au-dessus du bytecode : il ne rend rien a cette zone-ci.
        //
        // Sans reprise, au bout de quelques milliers de tics de creations et
        // de morts de taches le pointeur atteint la zone des enregistrements
        // et se met a l'ecraser. Le chainage `+4` d'un enregistrement recoit
        // alors un morceau de contexte, la liste libre s'y perd, le reservoir
        // tombe a sec, la creation d'entites s'arrete — et l'affichage part en
        // morceaux. C'est la cause premiere de ce que Julien voyait en combat,
        // et le garde-fou ci-dessous le dit au lieu de le subir en silence.
        // Le contexte s'etend de la PILE (sous bp) au sommet de sa zone : c'est
        // tout cet intervalle qu'il faut comparer, pas seulement bp..bp+size.
        var size = Desc(0x14);
        var bas = Math.Min(stackBase, bp - 0x40);
        if (_recordsDebut != 0 && bp + size > _recordsDebut && bas < _recordsFin
            && _collisionSignalee++ == 0)
            System.Console.Error.WriteLine(
                $"TAS SATURE tic {Tick} : le contexte {bas:X5}..{bp + size:X5} empiete sur le "
                + $"reservoir [{_recordsDebut:X5}..{_recordsFin:X5}] — la zone des taches "
                + $"ne redescend pas (IMG:083DC){(_reprendreContextes ? "" : ", ISHAR_TAS=0")}"
                // Le message disait que la zone MONTE, jamais pourquoi. Trois
                // causes donnent la meme montee et appellent trois correctifs
                // sans rapport : une FUITE (des taches qui meurent sans rendre
                // leur bloc), un EMIETTEMENT (des trous qu'aucune naissance ne
                // reprend), ou une DEMANDE reelle qui depasse la zone. Ces cinq
                // nombres les separent ; sans eux le correctif se choisit a
                // l'aveugle, et celui d'en face est un compactage de memoire.
                + $"\n    contextes : {_contextesNes} nes, {_contextesRendus} rendus, "
                + $"{_contextesReutilises} repris, {_contextesLibres.Count} trou(s) "
                + $"de {OctetsLibres} o au total, alloc {_allocPtr:X5}");

        // IMG:08286 — l'entree de la table d'objets recoit le contexte.
        Memory.WriteWord(Layout.ObjectTableOffset + tableEntry, (ushort)bp);

        // IMG:0828D..082BC — l'allocateur avance de [0x14], la zone est mise a zero.
        for (var k = 0; k < size; k += 2)
            Memory.WriteWord(bp + k, 0);

        // IMG:082BE..08368 — les champs du contexte, tels quels.
        var spOffset = (ushort)((stackBase - bp) & 0xFFFF);   // negatif : la pile est sous bp
        Memory.WriteWord(bp - 0x0A, spOffset);                // pointeur de pile de la VM
        Memory.WriteWord(bp - 0x1C, spOffset);
        Memory.WriteWord(bp - 0x1E, spOffset);

        var seg = (ushort)(basePtr / MainImage.Paragraph);    // la charge utile est alignee
        Memory.WriteWord(bp - 8, (ushort)(2 + Desc(2)));      // PC initial (offset)
        Memory.WriteWord(bp - 6, seg);                        // PC initial (segment)
        Memory.WriteWord(bp - 0x10, Desc(0));                 // identifiant
        Memory.WriteWord(bp - 0x14, 0);                       // bloc de script (offset 0...)
        Memory.WriteWord(bp - 0x12, seg);                     // ...du segment de la charge
        Memory.WriteByte(bp - 0x2E, Memory.ReadByte(basePtr + 5));
        Memory.WriteByte(bp - 2, 1);
        Memory.WriteByte(bp - 1, 1);
        Memory.WriteByte(bp - 4, 0xFF);
        Memory.WriteWord(bp - 0x1A, 0xFFFF);
        // ss:[0B06] (IMG:0825D) : la tache connait son propre rang dans la table.
        // Zero pour la racine ; les opcodes de son ecrit dessus (`czap`, `cnoise`).
        Memory.WriteWord(bp - 0x0E, (ushort)tableEntry);
        Memory.WriteByte(bp - 0x24, 2);
        Memory.WriteWord(bp - 0x18, 0);
        Memory.WriteWord(bp - 0x0C, 0);
        Memory.WriteWord(bp - 0x22, 0);
        Memory.WriteWord(bp - 0x20, 0);
        Memory.WriteByte(bp - 3, 0);
        Memory.WriteByte(bp - 0x25, 0);
        Memory.WriteByte(bp - 0x26, 0xFF);
        Memory.WriteByte(bp - 0x2A, 0);
        Memory.WriteByte(bp - 0x28, 0);
        Memory.WriteByte(bp - 0x2C, 0);
        Memory.WriteByte(bp - 0x2D, 0);
        Memory.WriteByte(bp - 0x2F, 0);
        Memory.WriteWord(bp - 0x32, 0);
        Memory.WriteWord(bp - 0x34, 0);
        Memory.WriteByte(bp - 0x30, 0);

        // IMG:07846, apres le retour : es:[bx-0x16] = 0, bx etant le contexte.
        Memory.WriteWord(bp - 0x16, 0);

        // Le pointeur d'avancement ne bouge QUE si c'est lui qui a servi.
        // Le rembobiner sur un bloc repris rendrait la place des contextes
        // vivants situes au-dessus — soit exactement la corruption qu'on repare.
        if (!reutilise)
            _allocPtr = bp + size;                        // ss:[0BD8] (IMG:08292)

        _blocDuContexte[bp] = (alloc, bp + size);
        _contextesNes++;

        _trace.Note($"objet {tableEntry} : contexte {bp:X5}, pile {stackBase:X5}, "
                    + $"zone de {size:X4} o, PC initial charge+{2 + Desc(2):X4}");
        return bp;
    }

    /// <summary>
    /// Charge une ressource-objet (LOGO.IO…) : charge utile à l'adresse de
    /// chargement, objet créé depuis son descripteur — le même schéma que la
    /// racine — et chaîné dans la liste des tâches de l'ordonnanceur.
    /// </summary>
    public bool LoadResourceObject(string name)
    {
        if (GameDirectory is null)
            return false;

        var path = FindGameFile(name);
        if (path is null)
        {
            _trace.Note($"ressource-objet « {name} » introuvable");
            return false;
        }

        var data = IoArchive.Load(path).Data;
        var basePtr = _loadPtr;
        Memory.Write(basePtr, data);
        _resources.Add((Memory.ReadWord(basePtr), basePtr, (data.Length + 15) & ~15));
        _loadPtr += (data.Length + 15) & ~15;

        var (entry, bp) = SpawnObject(basePtr);
        _trace.Note($"ressource-objet « {name} » : {data.Length} o a {basePtr:X5}, "
                    + $"objet {entry}, contexte {bp:X5}");
        return true;
    }

    /// <summary>Vrai quand le script a demandé la fin du programme (<c>op_44</c> depuis la racine).</summary>
    public bool Finished { get; private set; }

    /// <summary>L'entrée de la table d'objets qui porte ce contexte, ou -1.</summary>
    private int ObjectEntry(int ctx)
    {
        for (var e = 0; ;)
        {
            if (Memory.ReadWord(Layout.ObjectTableOffset + e) == ctx)
                return e;
            e = Memory.ReadWord(Layout.ObjectTableOffset + e + 4);
            if (e == 0)
                return -1;
        }
    }

    /// <summary>
    /// <c>IMG:306E</c> / <c>IMG:643C</c> — l'adresse d'une variable écrite en
    /// clair dans le flux : un mot de déplacement relatif au contexte courant,
    /// ou un zéro suivi d'un second mot, relatif au contexte racine.
    /// </summary>
    private int InlineVariable(ref int p)
    {
        var ctx = Context;
        var off = (short)Memory.ReadWord(p);
        p += 2;
        if (off == 0)
        {
            ctx = _rootContext;
            off = (short)Memory.ReadWord(p);
            p += 2;
        }

        return ctx + off;
    }

    /// <summary>
    /// <c>IMG:3AFA</c> + <c>IMG:4115</c> — retire un enregistrement : de la
    /// liste de sa tâche, de la chaîne d'affichage de son élément, puis retour
    /// à la liste libre.
    /// </summary>
    private void UnlinkRecord(int prev, int rec, short element)
    {
        var suivant = Memory.ReadWord(rec + 4);
        if (!MaillonValide(suivant))
            suivant = 0;

        // `prev` aussi : ecrire dans le `+4` d'un enregistrement DEJA LIBRE
        // coupe la liste libre en deux, et c'est par la qu'elle se perdait.
        if (prev == 0)                                    // IMG:3B0F / 3B19
            Memory.WriteWord(Context - 0x18, suivant);
        else if (MaillonValide(prev))
            Memory.WriteWord(prev + 4, suivant);

        DecrocherDeLElement(element, rec);

        Memory.WriteByte(rec, 1);                         // IMG:3B08 — « a retirer »
        // Ne JAMAIS mettre en tete de liste libre autre chose qu'un
        // enregistrement : c'est le dernier verrou, et le seul qui garantisse
        // que le reservoir survit a une chaine abimee.
        if (MaillonValide(rec) && rec != 0)
        {
            Memory.WriteWord(rec + 4, (ushort)_recordFreeHead);
            _recordFreeHead = rec;
        }
        _recordsRendus++;
    }

    private long _compactages, _compacteOctets, _compacteDeplaces, _compacteTaches,
                 _compacteRecalages, _compacteLutins, _lutinsVus, _pointeursPendus;
    private int _compactageSignale;

    /// <summary>
    /// Ce que le compactage du tas des ressources a repris : combien de fois,
    /// combien d'octets rendus, combien d'octets réellement <b>déplacés</b>,
    /// combien de tâches emportées avec la ressource, et combien de fois le
    /// compteur de programme vivant a dû être recalé.
    /// </summary>
    /// <remarks>
    /// <c>Deplaces</c> est la mesure qui compte. Décharger la ressource la plus
    /// haute ne bouge rien : l'adresse de chargement redescend, et les passes
    /// 4 et 5 n'ont personne à corriger. Tant que ce compte reste à zéro, une
    /// partie ne dit rien de ces deux passes-là — et le silence ressemble
    /// exactement à une réussite.
    /// </remarks>
    public (long Fois, long Octets, long Deplaces, long Taches, long Recalages,
            long Lutins, long LutinsVus, long Pendus) Compactages =>
        (_compactages, _compacteOctets, _compacteDeplaces, _compacteTaches, _compacteRecalages,
         _compacteLutins, _lutinsVus, _pointeursPendus);

    /// <summary>
    /// <c>IMG:07EE3</c>, appelé par <c>IMG:0803B</c> (décharge d'une ressource,
    /// <c>op_3D</c>) et par <c>IMG:07D4E</c> (rétrécissement d'un bloc) —
    /// reprend la place libérée : tout ce qui est au-dessus descend, et tout ce
    /// qui y menait est corrigé.
    /// </summary>
    /// <param name="debut">Premier octet repris ; aligné au paragraphe.</param>
    /// <param name="longueur">Nombre d'octets repris ; multiple de 16.</param>
    /// <param name="idDecharge">
    /// L'identifiant de la ressource déchargée, ou <c>null</c> pour un simple
    /// rétrécissement. C'est le <c>ss:[0BAB]</c> de l'original (<c>IMG:07ED0</c>
    /// le met à zéro, <c>IMG:080D8</c> à un) : à zéro, la passe qui tue les
    /// tâches de la ressource ne s'exécute pas.
    /// </param>
    /// <returns>
    /// De combien d'octets le bloc de script de la tâche COURANTE est descendu —
    /// zéro s'il n'a pas bougé. Le compteur de programme vivant est une adresse
    /// linéaire tenue hors de la mémoire de la VM ; l'appelant a seul le moyen
    /// de le recaler. C'est le <c>script-&gt;pc -= length</c> du témoin.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Sans cela le tas ne se retasse jamais, et il est <b>borné</b> : une tâche
    /// retient le segment de son code sur seize bits (<c>bp-6</c>), ce qui
    /// plafonne l'adressable à un mégaoctet. Le jeu charge une vingtaine de
    /// ressources en réutilisant sans cesse les mêmes adresses — il épuise ce
    /// mégaoctet bien avant la fin s'il ne récupère rien.
    /// </para>
    /// <para>
    /// <b>Ce que le déplacement laisse derrière lui</b>, dans l'ordre des cinq
    /// passes de <c>IMG:07EE3</c> :
    /// </para>
    /// <list type="number">
    /// <item>la copie et <c>ss:[0BCA]</c> — <c>_loadPtr</c> (<c>07EEC</c>..<c>07F36</c>) ;</item>
    /// <item>le retrait de l'entrée d'<c>atprog</c> (<c>07F4C</c>..<c>07F71</c>) —
    ///       c'est le <c>_resources.RemoveAt</c> de l'appelant, la table étant
    ///       ici une liste et non une zone à retasser ;</item>
    /// <item>les adresses des ressources survivantes (<c>07F88</c>..<c>07FA9</c>) ;</item>
    /// <item>les tâches (<c>07FAA</c>..<c>07FEC</c>) : celles de la ressource
    ///       déchargée meurent, les autres voient corriger leur bloc de script
    ///       (<c>bp-0x14</c>) et leur point de reprise (<c>bp-8</c>) ;</item>
    /// <item>les lutins (<c>07FEE</c>..<c>0802F</c>) : dans la chaîne
    ///       d'affichage de chaque élément, le <c>newad</c> validé
    ///       (<c>+0x08</c>) et celui en attente (<c>+0x12</c>) — les
    ///       <c>sprite-&gt;newad</c> et <c>sprite-&gt;data</c> du témoin.</item>
    /// </list>
    /// <para>
    /// Les quatre et cinq manquaient. Elles ne manquaient pas sans conséquence :
    /// depuis que la copie est portée, la mémoire bouge, et un enregistrement
    /// d'affichage qui garde l'ancienne adresse de sa forme la lit désormais
    /// chez son voisin. Porter la copie seule était pire que ne rien porter.
    /// </para>
    /// <para>
    /// Les contextes eux-mêmes ne bougent pas : ils vivent sous le bytecode,
    /// dans une zone que le compactage de <c>IMG:07EE3</c> ne touche pas.
    /// Celui de <c>IMG:0837D</c>, qui redescend la zone des tâches, reste une
    /// déviation assumée — <see cref="_contextesLibres"/> tient une liste libre
    /// à sa place.
    /// </para>
    /// </remarks>
    private int Compacter(int debut, int longueur, ushort? idDecharge)
    {
        if (longueur <= 0)
            return 0;

        _compactages++;
        _compacteOctets += longueur;

        var blocCourantAvant = Memory.ReadWord(Context + FieldScriptBlock + 2);

        var apres = debut + longueur;
        var aDeplacer = Math.Max(0, _loadPtr - apres);
        _compacteDeplaces += aDeplacer;
        Memory.Deplacer(debut, apres, aDeplacer);
        _loadPtr -= longueur;

        for (var i = 0; i < _resources.Count; i++)
            if (_resources[i].Address >= debut)
                _resources[i] = _resources[i] with { Address = _resources[i].Address - longueur };

        var paragraphes = (ushort)(longueur / MainImage.Paragraph);

        bool Corriger(int champ)
        {
            if (Memory.ReadFarPointer(champ) < debut)
                return false;

            Memory.WriteWord(champ + 2, (ushort)(Memory.ReadWord(champ + 2) - paragraphes));
            return true;
        }

        // -- IMG:07FAA : les taches ------------------------------------------
        //
        // La boucle part du chainage de l'entree 0 (`sub bx,bx` puis
        // `mov bx, es:[bx+di+4]`) : la RACINE n'est pas visitee. Son bloc est
        // MAIN.IO, le plus bas de tous, et ne descend donc jamais.
        //
        // Le successeur est lu AVANT la mise a mort. L'original ne le fait pas
        // — `IMG:07FDC` reboucle sur `bx` alors que `IMG:08422` vient d'y
        // ranger la tete de la liste LIBRE, et la boucle s'en va parcourir les
        // entrees mortes. Le temoin contourne par `entidx = prevent` ; ici il
        // suffit de garder le suivant sous la main. Divergence assumee : c'est
        // un defaut de l'original, pas une regle du moteur.
        var table = Layout.ObjectTableOffset;
        var garde = 0;
        for (var e = (int)Memory.ReadWord(table + 4); e != 0 && garde++ < 256;)
        {
            var suivant = (int)Memory.ReadWord(table + e + 4);
            var ctx = Memory.ReadWord(table + e);
            if (ctx != 0)
            {
                if (idDecharge is { } id && Memory.ReadWord(ctx - 0x10) == id)
                {
                    _trace.Note($"compactage : la tache {e} tenait la ressource {id:X}");
                    _compacteTaches++;
                    KillTask(e, 'c');                     // IMG:07FD9
                }
                else
                {
                    Corriger(ctx + FieldScriptBlock);     // IMG:07FE4 : bp-0x14
                    Corriger(ctx - 8);                    // IMG:07FE8 : bp-8
                }
            }

            e = suivant;
        }

        // -- IMG:07FEE : les lutins ------------------------------------------
        //
        // `bx = es:[bx+si+2]` donne le NOEUD de l'element, et la chaine
        // commence a `[noeud+6]` : le noeud lui-meme n'est pas un
        // enregistrement, et lui retrancher une longueur ecrirait dans le bloc
        // d'element du contexte racine sans que rien ne le signale.
        foreach (var element in ElementIds)
        {
            var noeud = Memory.ReadWord(_rootContext + element + 2);
            if (noeud == 0)
                continue;

            var n = 0;
            for (var rec = Memory.ReadWord(noeud + 6);
                 rec != 0 && n++ < 600 && MaillonValide(rec);
                 rec = Memory.ReadWord(rec + 6))
            {
                _lutinsVus++;
                if (Corriger(rec + 0x08))                 // IMG:08019 : newad valide
                    _compacteLutins++;
                if (Corriger(rec + 0x12))                 // IMG:08023 : newad en attente
                    _compacteLutins++;
            }
        }

        VerifierPointeurs(longueur);
        DecrireCompactage(debut, longueur, aDeplacer, idDecharge);

        var descendu = (blocCourantAvant - Memory.ReadWord(Context + FieldScriptBlock + 2))
                       * MainImage.Paragraph;
        if (descendu <= 0)
            return 0;

        _compacteRecalages++;
        return descendu;
    }

    /// <summary>
    /// Après un compactage : tout pointeur vivant doit désigner la mémoire
    /// telle qu'elle est MAINTENANT. Compte ceux qui désignent l'ancienne.
    /// </summary>
    /// <remarks>
    /// <para>
    /// C'est le contrôle indépendant des passes 4 et 5 de
    /// <see cref="Compacter"/>. Il n'emprunte pas leurs chemins : il balaie
    /// <b>tout</b> le réservoir d'enregistrements, la liste libre exceptée, et
    /// toutes les tâches. Un enregistrement qu'une chaîne d'affichage a perdu
    /// de vue ne serait pas corrigé par la passe 5 — et c'est exactement ce
    /// qu'un contrôle qui suit les mêmes chaînes ne peut pas voir.
    /// </para>
    /// <para>
    /// Le critère des tâches est exact, pas approché : <c>bp-0x14</c> n'est
    /// écrit qu'à la naissance de l'objet (<c>IMG:08268</c>), avec l'adresse de
    /// chargement de sa ressource et un offset nul. Il doit donc valoir, à tout
    /// instant, l'adresse de l'une des ressources chargées. Une seule qui n'y
    /// soit pas, et une tâche exécute du bytecode qui a déménagé.
    /// </para>
    /// <para>
    /// Celui des enregistrements est plus lâche — <c>+0x12</c> désigne une
    /// entrée de table quelque part <i>dans</i> une ressource — mais il suffit
    /// à dire l'essentiel : au-delà de l'adresse de chargement il n'y a plus
    /// rien, et lire là c'est lire ce que le prochain chargement y écrira.
    /// </para>
    /// </remarks>
    private void VerifierPointeurs(int longueur)
    {
        if (_recordsDebut == 0)
            return;

        var bases = _resources.Select(r => r.Address).ToHashSet();
        var pendus = new List<string>();
        var combien = 0;

        // Le compte est tenu à part de l'échantillon : une liste bornée qui
        // sert AUSSI de compteur sature, et un compteur qui sature dans une
        // ligne de rapport ment plus tard.
        void Noter(string quoi, int cible)
        {
            combien++;
            if (pendus.Count < 8)
                pendus.Add($"{quoi} -> {cible:X5}");
        }

        var libres = new HashSet<int>();
        for (var r = _recordFreeHead; r != 0 && DansLeReservoir(r) && libres.Add(r);)
            r = Memory.ReadWord(r + 4);

        // `Boot` réserve les TROIS premiers enregistrements — la liste libre
        // commence à `z + 2 + 3 * RecordSize` et le troisième porte l'état
        // `0xFE`. Ils ne sont ni libres ni vivants ; les balayer les ferait
        // passer pour perdus. `AuditReservoir` les écarte de même.
        for (var r = _recordsDebut + 2 + 3 * RecordSize;
             r + RecordSize <= _recordsFin; r += RecordSize)
        {
            if (libres.Contains(r))
                continue;

            foreach (var champ in (int[])[0x08, 0x12])
            {
                var cible = Memory.ReadFarPointer(r + champ);
                if (cible != 0 && (cible < Layout.ScriptOffset || cible >= _loadPtr))
                    Noter($"enr {r:X5}+{champ:X2}", cible);
            }
        }

        var table = Layout.ObjectTableOffset;
        var garde = 0;
        for (var e = 0; garde++ < 256;)
        {
            var ctx = Memory.ReadWord(table + e);
            if (ctx != 0)
            {
                var bloc = Memory.ReadFarPointer(ctx + FieldScriptBlock);
                if (!bases.Contains(bloc))
                    Noter($"tache {e} bp-14", bloc);
            }

            e = Memory.ReadWord(table + e + 4);
            if (e == 0)
                break;
        }

        if (combien == 0)
            return;

        _pointeursPendus += combien;
        if (_compactageSignale++ == 0)
            System.Console.Error.WriteLine(
                $"POINTEUR PENDU tic {Tick} : apres un compactage de {longueur} o, "
                + $"chargement en {_loadPtr:X5}, ressources "
                + string.Join("/", _resources.Select(r => $"{r.Address:X5}")) + " — "
                + $"{combien} perime(s), dont " + string.Join(", ", pendus));

        _trace.Note($"compactage : {combien} pointeur(s) perime(s)");
    }

    /// <summary>
    /// <c>ISHAR_COMPACT=1</c> — une ligne par compactage : ce qui est repris,
    /// ce qui bouge, et surtout <b>qui</b> avait quelque chose à corriger.
    /// </summary>
    /// <remarks>
    /// Les passes 4 et 5 peuvent ne rien faire pour deux raisons opposées :
    /// parce qu'elles sont justes, ou parce qu'il n'y avait personne. Sans ce
    /// relevé les deux se ressemblent. Dans l'introduction c'est le second cas
    /// — les seules tâches vivantes tiennent <c>MAIN.IO</c>, qui est sous la
    /// zone déplacée, et les chaînes d'affichage sont vides à ces instants.
    /// </remarks>
    private void DecrireCompactage(int debut, int longueur, int deplaces, ushort? idDecharge)
    {
        if (Environment.GetEnvironmentVariable("ISHAR_COMPACT") != "1")
            return;

        var taches = new List<string>();
        var table = Layout.ObjectTableOffset;
        var garde = 0;
        for (var e = 0; garde++ < 256;)
        {
            var ctx = Memory.ReadWord(table + e);
            if (ctx != 0)
                taches.Add($"{e}:{Memory.ReadWord(ctx - 0x10):X}@"
                           + $"{Memory.ReadFarPointer(ctx + FieldScriptBlock):X5}");

            e = Memory.ReadWord(table + e + 4);
            if (e == 0)
                break;
        }

        var elements = ElementIds.Select(el =>
        {
            var noeud = Memory.ReadWord(_rootContext + el + 2);
            var k = 0;
            for (var r = noeud == 0 ? 0 : Memory.ReadWord(noeud + 6);
                 r != 0 && k < 600; r = Memory.ReadWord(r + 6))
                k++;
            return $"{el:X}x{k}";
        });

        System.Console.Error.WriteLine(
            $"COMPACT tic {Tick} : ressource {idDecharge:X} en {debut:X5}, {longueur} o repris, "
            + $"{deplaces} deplaces, chargement -> {_loadPtr:X5}"
            + $"\n    taches  : {string.Join(" ", taches)}"
            + $"\n    elements: {string.Join(" ", elements)}");
    }

    /// <summary>
    /// Rend à la liste libre tous les enregistrements d'un contexte, et les
    /// sort des chaînes d'affichage de leurs éléments.
    /// </summary>
    /// <remarks>
    /// C'est le corps commun de la fin de tâche (<c>IMG:400F</c>) et de
    /// <c>ccancall</c> (<c>op_DC</c>), qui efface tout ce que le script a posé
    /// sans le tuer lui-même. La tête de chaîne est <c>es:[bp-0x18]</c>.
    /// </remarks>
    private int ViderEnregistrements(int ctx)
    {
        var garde = 0;
        var tete = Memory.ReadWord(ctx - 0x18);
        for (var rec = MaillonValide(tete) ? tete : 0; rec != 0 && garde++ < 600;)
        {
            var suivant = Memory.ReadWord(rec + 4);
            if (!MaillonValide(suivant))
                suivant = 0;

            // Sortie de la chaine d'affichage de l'element (liens +6).
            var element = Memory.ReadWord(rec + 2);
            DecrocherDeLElement(element, rec);

            if (MaillonValide(rec) && rec != 0)                // IMG:400F
            {
                Memory.WriteWord(rec + 4, (ushort)_recordFreeHead);
                _recordFreeHead = rec;
            }
            _recordsRendus++;
            rec = suivant;
        }

        Memory.WriteWord(ctx - 0x18, 0);
        if (_espionEnr)
            System.Console.Error.WriteLine(
                $"ENR tic {Tick} : ViderEnregistrements ctx {ctx:X5} -> {garde} rendu(s)"
                + (MaillonValide(tete) ? "" : $" [tete {tete:X5} INVALIDE]"));
        return garde;
    }

    /// <summary>
    /// <c>IMG:0837D</c> — tue une tâche : ses enregistrements retournent à la
    /// liste libre (et quittent les chaînes d'affichage), son entrée de la table
    /// d'objets est déchaînée puis rendue.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Elle redescend aussi la zone des tâches — <c>IMG:083DC</c> (la copie),
    /// <c>IMG:083DE</c> (<c>finent</c> recule), <c>IMG:08402</c> (les
    /// contextes survivants). C'est le <b>seul</b> mécanisme de reprise de
    /// <c>ss:[0BD8]</c> ; le listing le dit sans détour, et une liste libre ne
    /// le remplace qu'à peu près. Voir <see cref="DescendreZone"/>.
    /// </para>
    /// </remarks>
    private void KillTask(int entry, char par = '?')
    {
        var ctx = Memory.ReadWord(Layout.ObjectTableOffset + entry);
        if (ctx == 0)
            return;

        // AVANT de porter le compactage de la zone (IMG:083DC), il faut savoir
        // si le cas dangereux se presente : la tache qui TUE est-elle au-dessus
        // de sa victime ? Si oui, son propre bloc descend sous ses pieds, et
        // `Context`, `Pc`, `TaskBase` — tenus hors de la memoire de la VM —
        // deviennent faux. L'original s'en sort en relancant l'interpretation
        // (IMG:0837D, cinquieme appelant de la boucle) ; nous, il faudrait les
        // recaler. Compter d'abord, porter ensuite.
        _mortsPar[par] = _mortsPar.GetValueOrDefault(par) + 1;
        if (Context > ctx && Context != _rootContext)
            _mortsAuDessus++;

        ViderEnregistrements(ctx);                        // IMG:083AE — cerasall
        if (!DescendreZone(ctx))
            RendreContexte(ctx);                          // le repli : la liste libre
        Memory.WriteWord(Layout.ObjectTableOffset + entry, 0);

        for (var e = 0; ;)
        {
            var suivant = Memory.ReadWord(Layout.ObjectTableOffset + e + 4);
            if (suivant == entry)
            {
                Memory.WriteWord(Layout.ObjectTableOffset + e + 4,
                    Memory.ReadWord(Layout.ObjectTableOffset + entry + 4));
                break;
            }

            if (suivant == 0)
                break;
            e = suivant;
        }

        Memory.WriteWord(Layout.ObjectTableOffset + entry + 4, (ushort)_freeObjectHead);
        _freeObjectHead = entry;
        _objectCount--;
        if (_espionEnr)
            System.Console.Error.WriteLine($"ENR tic {Tick} : MORT tache entree {entry}, contexte {ctx:X5}");
        _trace.Note($"fin de tache : entree {entry}, contexte {ctx:X5}");
    }

    /// <summary>
    /// <c>IMG:8224</c> — dépile une entrée de la liste libre de la table
    /// d'objets, la chaîne juste après l'entrée courante, et construit son
    /// contexte depuis le descripteur de la ressource.
    /// </summary>
    /// <summary>
    /// <c>IMG:08228</c> — prend une entrée à la liste libre et l'insère dans la
    /// chaîne d'ordonnancement, <b>juste derrière la tâche courante</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>bp = ss:[0B02]</c> est l'entrée en cours d'exécution, et c'est son
    /// champ <c>+4</c> que la routine réécrit — pas celui de la racine.
    /// L'insérer en tête de chaîne la plaçait <b>avant</b> sa créatrice :
    /// <c>presen.IO</c> engendrait <c>preson.IO</c>, qui se retrouvait derrière
    /// elle dans la table mais devant elle dans le tour, et ne jouait jamais au
    /// bon moment. L'ordre de la chaîne est aussi celui du tri d'affichage.
    /// </para>
    /// </remarks>
    private (int Entry, int Context) SpawnObject(int basePtr)
    {
        var courante = _taskIndex;                        // ss:[0B02] (IMG:0822D)
        var entry = _freeObjectHead;                      // ss:[0BDE]
        var suivant = Memory.ReadWord(Layout.ObjectTableOffset + courante + 4);
        Memory.WriteWord(Layout.ObjectTableOffset + courante + 4, (ushort)entry);
        _freeObjectHead = Memory.ReadWord(Layout.ObjectTableOffset + entry + 4);
        Memory.WriteWord(Layout.ObjectTableOffset + entry + 4, (ushort)suivant);
        _objectCount++;                                   // ss:[0BDC] (IMG:0824B)
        return (entry, CreateObjectFrom(basePtr, entry));
    }

    private int _allocPtr;              // ss:[0BD8] — allocation par avancement

    /// <summary>
    /// Les blocs de contexte rendus par les tâches mortes, prêts à resservir,
    /// triés par adresse et fusionnés dès qu'ils se touchent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// L'original ne tient pas de liste : il <b>compacte</b> (<c>IMG:837D</c>),
    /// c'est-à-dire qu'il descend tout ce qui surplombe le bloc mort et corrige
    /// les pointeurs derrière lui. Il le fait parce qu'une tâche retient le
    /// segment de son code sur <b>seize bits</b> : la place doit rester d'un
    /// seul tenant, sans quoi le mégaoctet adressable se perd en trous.
    /// </para>
    /// <para>
    /// Cette contrainte-là n'existe pas ici — la mémoire est plate et les
    /// contextes sont désignés par une adresse entière. Reprendre la place
    /// <b>sur place</b> obtient donc le même effet sans rien déplacer, et
    /// surtout sans avoir à relire un <c>ctx</c> devenu périmé au milieu d'un
    /// opcode : <c>op_DE</c> tue une tâche depuis l'exécution d'<b>une
    /// autre</b>, et <see cref="RunTask"/> tient son contexte en paramètre tout
    /// le tour durant. C'est une déviation assumée, et c'est la raison.
    /// </para>
    /// </remarks>
    private readonly List<(int Debut, int Fin)> _contextesLibres = [];

    /// <summary>
    /// Les blocs rendus pendant le tic en cours, qui n'entreront dans la liste
    /// libre qu'au tic suivant.
    /// </summary>
    /// <remarks>
    /// Une tâche peut mourir alors que son contexte est encore tenu en
    /// variable locale — elle-même, par <c>op_DE</c> sur sa propre poignée, ou
    /// par <c>ccancall</c>. Servir sa place à une naissance du <b>même</b> tic
    /// la ferait réécrire sous les pieds de qui la lit encore. Un tic d'attente
    /// coûte quelques centaines d'octets et supprime la classe entière.
    /// </remarks>
    private readonly List<(int Debut, int Fin)> _contextesEnQuarantaine = [];

    /// <summary>Le bloc occupé par chaque contexte vivant, indexé par son <c>bp</c>.</summary>
    private readonly Dictionary<int, (int Debut, int Fin)> _blocDuContexte = [];

    private long _contextesRendus, _contextesReutilises, _contextesNes;

    /// <summary>Par quel chemin les tâches meurent, et combien tuent d'en haut.</summary>
    private readonly Dictionary<char, long> _mortsPar = [];
    private long _mortsAuDessus;

    /// <summary>Les morts de tâches par opcode, et celles où le tueur est au-dessus.</summary>
    public (string Par, long AuDessus) Morts =>
        (string.Join(" ", _mortsPar.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}")),
         _mortsAuDessus);

    /// <summary>
    /// <c>ISHAR_TAS=0</c> — rend l'allocateur à son avancement pur, sans reprise.
    /// </summary>
    /// <remarks>
    /// Le défaut qu'on vient de réparer se rejoue ainsi à volonté : sans
    /// reprise, le pointeur monte jusqu'au réservoir d'enregistrements et
    /// l'écrase (§AO). C'est l'interrupteur qui permet de TRANCHER, comme
    /// <c>ISHAR_TRI</c> et <c>ISHAR_EFFACE</c> — la mesure des deux côtés vaut
    /// mieux que la conviction d'un seul.
    /// </remarks>
    private readonly bool _reprendreContextes =
        Environment.GetEnvironmentVariable("ISHAR_TAS") != "0";

    /// <summary>
    /// <c>ISHAR_TAS=1</c> — s'en tenir à la liste libre, sans le compactage.
    /// </summary>
    /// <remarks>
    /// Trois états, comme <c>ISHAR_TRI</c> et <c>ISHAR_EFFACE</c> : <c>0</c>
    /// l'avancement pur (rejoue le §AO), <c>1</c> la liste libre seule (le
    /// portage d'hier, celui qui a sauté chez Julien), et par défaut le
    /// compactage du binaire. Mesurer les trois vaut mieux que croire l'un.
    /// </remarks>
    private readonly bool _compactageZone =
        Environment.GetEnvironmentVariable("ISHAR_TAS") != "1";

    private long _zoneCompactages, _zoneOctets, _zoneRefus;

    /// <summary>Le compactage de la zone des tâches : fois, octets repris, refus.</summary>
    public (long Fois, long Octets, long Refus) CompactagesZone =>
        (_zoneCompactages, _zoneOctets, _zoneRefus);

    /// <summary>Combien de blocs de contexte sont nés, ont été rendus, et resservis.</summary>
    public (long Nes, long Rendus, long Reutilises, int Libres, int Octets) Contextes =>
        (_contextesNes, _contextesRendus, _contextesReutilises,
         _contextesLibres.Count, OctetsLibres);

    /// <summary>Les octets que la liste libre tient, tous trous confondus.</summary>
    /// <remarks>
    /// Le NOMBRE de trous ne dit rien seul : trois trous de mille octets et
    /// trois cents trous de dix ne se corrigent pas de la même façon.
    /// </remarks>
    private int OctetsLibres => _contextesLibres.Sum(b => b.Fin - b.Debut);

    /// <summary>
    /// <c>IMG:083B1</c>..<c>08405</c> — la zone des tâches REDESCEND : le bloc
    /// du mort est recouvert par tout ce qui le surplombe, l'allocateur recule
    /// d'autant, et les contextes survivants sont recalés.
    /// </summary>
    /// <remarks>
    /// <para>
    /// C'est ce qui manquait, et la mesure l'a tranché. Une partie de Julien,
    /// arrêtée au tic 11 123 : <b>582 contextes nés, 560 rendus</b> — aucune
    /// fuite — mais la place libre tenait en <b>cinq trous de 1 148 o</b>
    /// quand la naissance suivante en demandait <b>408 d'un seul tenant</b>.
    /// Il y avait donc presque trois fois assez de place, et pas une case où
    /// la mettre : l'allocateur a avancé, et il est entré dans le réservoir
    /// d'enregistrements. Une liste libre recolle les trous VOISINS ; seul le
    /// déplacement les rend voisins.
    /// </para>
    /// <para>
    /// Ce que l'original n'a pas à corriger et nous si : <c>Context</c> est
    /// tenu hors de la mémoire de la VM. Les pointeurs de pile, eux, sont
    /// rangés en relatif (<c>spOffset</c>, <c>bp-0x0A</c>) et voyagent avec
    /// leur bloc — <c>ss:[0C56]</c> compris. Les enregistrements ne portent
    /// aucune adresse de contexte (<see cref="AllocateRecord"/>), et les
    /// nœuds d'élément vivent dans la RACINE, qui est le bloc le plus bas et
    /// ne bouge jamais.
    /// </para>
    /// <para>
    /// <b>Un refus, et il est mesuré.</b> Si la tâche qui tue est un AUTRE
    /// contexte situé au-dessus de sa victime, son propre bloc descendrait
    /// sous ses pieds au milieu de son tour. L'original relance
    /// l'interprétation (<c>IMG:0837D</c> est le cinquième appelant de la
    /// boucle) ; ici on rend la main à la liste libre pour cette mort-là.
    /// Compté sur 142 morts de tâches en jouant — parties relancées et marche
    /// — le cas ne s'est présenté <b>aucune fois</b>. Le suicide (<c>op_44</c>,
    /// le contexte courant EST la victime) ne compte pas : la tâche s'arrête
    /// aussitôt.
    /// </para>
    /// </remarks>
    private bool DescendreZone(int bp)
    {
        if (!_compactageZone || !_reprendreContextes)
            return false;

        if (!_blocDuContexte.TryGetValue(bp, out var bloc))
            return false;                                 // la racine, ou déjà rendu

        if (Context >= bloc.Fin)                          // le tueur est au-dessus
        {
            _zoneRefus++;
            return false;
        }

        _blocDuContexte.Remove(bp);
        var recul = bloc.Fin - bloc.Debut;

        // IMG:083CD..083DC — `rep movsw` : de la fin du mort jusqu'à `finent`.
        Memory.Deplacer(bloc.Debut, bloc.Fin, _allocPtr - bloc.Fin);
        _allocPtr -= recul;                               // IMG:083DE
        _zoneCompactages++;
        _zoneOctets += recul;

        // IMG:083EA..08405 — la table d'objets, chaîne ACTIVE : tout contexte
        // au-dessus du mort recule d'autant. Le mort lui-même vaut `bp` et
        // n'est donc pas touché ; son entrée est rendue juste après.
        for (var e = 0; ;)
        {
            var c = Memory.ReadWord(Layout.ObjectTableOffset + e);
            if (c > bp)
                Memory.WriteWord(Layout.ObjectTableOffset + e, (ushort)(c - recul));

            e = Memory.ReadWord(Layout.ObjectTableOffset + e + 4);
            if (e == 0)
                break;
        }

        // Nos propres tables, que l'original n'a pas.
        foreach (var k in _blocDuContexte.Keys.Where(k => k > bp).ToList())
        {
            var b = _blocDuContexte[k];
            _blocDuContexte.Remove(k);
            _blocDuContexte[k - recul] = (b.Debut - recul, b.Fin - recul);
        }

        for (var i = 0; i < _contextesLibres.Count; i++)
            if (_contextesLibres[i].Debut > bp)
                _contextesLibres[i] = (_contextesLibres[i].Debut - recul,
                                       _contextesLibres[i].Fin - recul);
        for (var i = 0; i < _contextesEnQuarantaine.Count; i++)
            if (_contextesEnQuarantaine[i].Debut > bp)
                _contextesEnQuarantaine[i] = (_contextesEnQuarantaine[i].Debut - recul,
                                              _contextesEnQuarantaine[i].Fin - recul);

        if (Context > bp)
            Context -= recul;

        _contextesRendus++;
        return true;
    }

    /// <summary>
    /// Rend le bloc d'un contexte mort — en quarantaine jusqu'au tic suivant.
    /// </summary>
    private void RendreContexte(int bp)
    {
        if (!_blocDuContexte.Remove(bp, out var bloc) || !_reprendreContextes)
            return;                                       // racine, ou déjà rendu

        _contextesRendus++;
        _contextesEnQuarantaine.Add(bloc);
    }

    /// <summary>
    /// Verse la quarantaine dans la liste libre. Appelé au sommet du tic.
    /// </summary>
    private void LibererQuarantaine()
    {
        foreach (var bloc in _contextesEnQuarantaine)
            InsererLibre(bloc);
        _contextesEnQuarantaine.Clear();
    }

    /// <summary>
    /// Range un bloc dans la liste libre, en le fusionnant avec ses voisins.
    /// </summary>
    /// <remarks>
    /// Sans fusion, mille morts de tâches de tailles voisines émiettent la zone
    /// en mille trous dont aucun ne resservirait : la liste libre serait pleine
    /// et l'allocation continuerait d'avancer, ce qui est exactement la panne
    /// qu'on répare. Le bloc qui touche le sommet ne se garde pas — il se rend
    /// au pointeur d'avancement, seul moyen que la zone <b>redescende</b>.
    /// </remarks>
    private void InsererLibre((int Debut, int Fin) bloc)
    {
        if (bloc.Fin <= bloc.Debut)
            return;

        var i = _contextesLibres.FindIndex(b => b.Debut > bloc.Debut);
        if (i < 0)
            i = _contextesLibres.Count;
        _contextesLibres.Insert(i, bloc);

        if (i + 1 < _contextesLibres.Count && _contextesLibres[i].Fin == _contextesLibres[i + 1].Debut)
        {
            _contextesLibres[i] = (_contextesLibres[i].Debut, _contextesLibres[i + 1].Fin);
            _contextesLibres.RemoveAt(i + 1);
        }

        if (i > 0 && _contextesLibres[i - 1].Fin == _contextesLibres[i].Debut)
        {
            _contextesLibres[i - 1] = (_contextesLibres[i - 1].Debut, _contextesLibres[i].Fin);
            _contextesLibres.RemoveAt(i);
        }

        if (_contextesLibres.Count > 0 && _contextesLibres[^1].Fin == _allocPtr)
        {
            _allocPtr = _contextesLibres[^1].Debut;
            _contextesLibres.RemoveAt(_contextesLibres.Count - 1);
        }
    }

    /// <summary>
    /// Cherche le plus petit bloc libre qui contienne <paramref name="besoin"/>
    /// octets, et le retire de la liste — en rendant le reste s'il en reste.
    /// </summary>
    /// <remarks>
    /// Le PLUS PETIT qui convienne, pas le premier venu : les contextes de
    /// monstres d'un même type ont tous la même taille, donc l'ajustement est
    /// souvent exact et la zone ne s'émiette pas.
    /// </remarks>
    private bool TrouverLibre(int besoin, out int alloc)
    {
        alloc = 0;
        var meilleur = -1;
        var meilleureTaille = int.MaxValue;

        for (var i = 0; i < _contextesLibres.Count; i++)
        {
            var taille = _contextesLibres[i].Fin - _contextesLibres[i].Debut;
            if (taille < besoin || taille >= meilleureTaille)
                continue;
            (meilleur, meilleureTaille) = (i, taille);
        }

        if (meilleur < 0)
            return false;

        var bloc = _contextesLibres[meilleur];
        alloc = bloc.Debut;
        if (meilleureTaille > besoin)
            _contextesLibres[meilleur] = (bloc.Debut + besoin, bloc.Fin);
        else
            _contextesLibres.RemoveAt(meilleur);

        _contextesReutilises++;
        return true;
    }
    private int _loadPtr;               // ss:[0BCA]:[0BC8] — adresse de chargement des ressources
    private int _payloadLength;         // taille de la charge utile du script principal
    private bool _tickYield;            // vrai si le dernier arret etait op_42
    private bool _inLayer;              // ss:[0C13] — dans une pile de couches (IMG:3455)
    private bool _useRootBlocks;        // ss:[0C15] — bloc resolu dans la racine (IMG:39F5)
    private bool _forceNewRecord;       // ss:[0C14] — allouer un enregistrement neuf (IMG:34BC)
    private short _lastStored;          // resultat de la derniere destination (op_2B..2D)
    private readonly List<(ushort Id, int Address, int Length)> _resources = [];   // table ss:[0BC2]

    /// <summary>Ressources chargées : identifiant → adresse de la charge utile.</summary>
    public IReadOnlyList<(ushort Id, int Address, int Length)> Resources => _resources;

    /// <summary>
    /// <c>IMG:026A6</c> — entre dans le fil principal du contexte courant :
    /// <c>lds si, es:[bp-8]</c>.
    /// </summary>
    /// <remarks>
    /// C'est le chemin réellement pris à la première passe de l'ordonnanceur :
    /// <c>bp-0x24 = 2</c> fait sauter le bloc du gestionnaire, <c>bp-4 = 0xFF</c>
    /// passe à 1, <c>bp-1</c> tombe à 0, et l'exécution entre par <c>bp-8</c>.
    /// </remarks>
    public void EnterMain()
    {
        Memory.Context = "entree du fil principal (bp-8)";
        Pc = Memory.ReadFarPointer(Context - 8);
        _trace.Note($"fil principal : PC = {Pc:X5}");
    }

    /// <summary>
    /// <c>IMG:02632</c> — sélectionne la tâche suivante et charge son contexte.
    /// </summary>
    /// <param name="taskIndex">Index de tâche, <c>ss:[0B02]</c>. Le prologue démarre à 0.</param>
    /// <returns>Faux si l'entrée d'objet n'est pas exploitable.</returns>
    public bool Schedule(int taskIndex)
    {
        Memory.Context = $"ordonnanceur, objet {taskIndex}";
        var table = Layout.ObjectTableOffset;

        // IMG:0264C  mov bp, es:[bx+si]
        var ctx = Memory.ReadWord(table + taskIndex);
        if (ctx == 0)
        {
            _trace.Note($"objet {taskIndex} : pointeur de contexte nul a {table + taskIndex:X5}");
            return false;
        }

        Context = ctx;
        return true;
    }

    /// <summary>
    /// Positionne le compteur de programme depuis le contexte courant.
    /// </summary>
    /// <param name="field">
    /// <c>6</c> ou <c>0x0A</c> — les deux champs du bloc de script portant un
    /// déplacement relatif (<c>IMG:026BA</c> et <c>IMG:0266B</c>).
    /// </param>
    public bool EnterScript(int field)
    {
        Memory.Context = $"bloc de script, champ +{field:X2}";

        // IMG:02667  lds si, ptr es:[bp-0x14]
        var block = Memory.ReadFarPointer(Context + FieldScriptBlock);
        var delta = Memory.ReadWord(block + field);
        if (delta == 0)
            return false;

        // IMG:02672  lea si, [bx+si+0x0A]
        Pc = block + field + delta;
        _trace.Note($"bloc {block:X5}, champ +{field:X2} = {delta:X4} -> point d'entree {Pc:X5}");
        return true;
    }

    /// <summary>Place directement le compteur de programme — pour les essais dirigés.</summary>
    public void SetPc(int pc) => Pc = pc;

    /// <summary>
    /// <c>IMG:026EB</c> — la boucle d'interprétation : lit un octet d'opcode, appelle
    /// son gestionnaire, recommence.
    /// </summary>
    /// <param name="maxSteps">Borne le nombre d'instructions, pour ne pas boucler.</param>
    /// <returns>Le nombre d'instructions franchies.</returns>
    public int Run(int maxSteps)
    {
        var steps = 0;
        var depart = Pc;
        while (steps < maxSteps)
        {
            var pc = Pc;
            Memory.Context = $"bytecode {pc:X5}";

            byte op;
            try
            {
                // Executer de la memoire jamais ecrite est une desynchronisation
                // certaine : on s'arrete au premier octet, pres du point de derive.
                if (!Memory.IsWritten(pc))
                {
                    _trace.Stop(pc, "compteur de programme en memoire jamais ecrite");
                    break;
                }

                op = Memory.ReadByte(pc);
            }
            catch (IndexOutOfRangeException)
            {
                _trace.Stop(pc, "sortie de l'image");
                break;
            }

            var info = OpcodeTable.All[op];
            int next;
            try
            {
                // Deux ecritures d'entier, sans allocation : de quoi situer un
                // gestionnaire qui ne rend jamais la main. Un opcode qui boucle
                // n'incremente pas `steps`, donc aucun repere pose DANS la
                // boucle ne le verrait.
                DernierPc = pc;
                DernierOp = op;
                next = Advance(pc + 1, op, info, out var text);
                _trace.Instruction(pc, op, text);

                // La dictee bornee du §AU : trois tics apres le masquage du
                // pointeur, et pas plus de 1200 lignes — de quoi lire une
                // decision de script sans noyer qui la relit.
                if (_sacFenetre >= 0 && Tick <= _sacFenetre
                    && Context == _derniereTachePose && _sacLignes++ < 4000)
                    System.Console.Error.WriteLine(
                        $"SACOP tic {Tick} ctx {Context:X5} {pc:X5} {op:X2} {text}");
            }
            catch (OperandEscape e)
            {
                // Le mode 3A rencontré en tête d'opérande abandonne l'opcode :
                // son `add sp,2 / ret` rend la main à la boucle, si étant déjà
                // passé l'octet d'échappement.
                next = e.Position;
                _trace.Instruction(pc, op, $"op_{op:X2} abandonne (mode 3A)");
            }
            catch (TaskYield)
            {
                _trace.Instruction(pc, op, "fin de tache");
                _trace.Stop(pc, "la tache s'est endormie (op_3F)");
                _tickYield = false;
                steps++;
                break;
            }
            catch (TickYield e)
            {
                _trace.Instruction(pc, op, "cede le tic");
                Pc = e.Position;
                _tickYield = true;
                steps++;
                break;
            }
            catch (FinDeCorps e)
            {
                // IMG:0281B — meme sortie que op_42, mais ce n'est pas un tic
                // cede : `again` ne doit pas s'en emouvoir.
                _trace.Instruction(pc, op, "fin du corps du gestionnaire");
                Pc = e.Position;
                steps++;
                break;
            }
            catch (InvalidDataException e)
            {
                _trace.Stop(pc, $"opcode {op:X2} : {e.Message}");
                break;
            }
            catch (IndexOutOfRangeException)
            {
                _trace.Stop(pc, $"opcode {op:X2} : sortie de l'image");
                break;
            }

            // Les retours et branchements arriere sont legitimes ; seul le saut
            // sur soi-meme est un blocage (la borne maxSteps couvre les boucles).
            if (next == pc)
            {
                _trace.Stop(pc, "saut sur place");
                break;
            }

            Pc = next;
            steps++;

            // Le chien de garde a besoin d'un repere DANS la boucle : sans lui
            // un tic interminable ne dit ni ou ni pourquoi.
            if ((steps & 0xFFFF) == 0)
                Etape = $"tache {_taskIndex}, {steps} pas, PC {Pc:X5}";
        }

        // Le budget épuisé n'est pas un arrêt : la boucle rend la main et le
        // tic suivant reprendra là. Mais un script qui l'épuise à CHAQUE tic
        // tourne à vide — il attend une condition que rien ne satisfait — et
        // le jeu paraît figé alors qu'il brûle du temps. Sans ce relevé, cela
        // ne se distingue pas d'un vrai blocage.
        if (steps >= maxSteps)
        {
            _budgetsEpuises++;
            if (_budgetsEpuises <= 20 || _budgetsEpuises % 2000 == 0)
            {
                var m = $"budget epuise ({maxSteps} pas) : tache {_taskIndex}, "
                        + $"contexte {Context:X5}, de {depart:X5} a {Pc:X5}"
                        + $" — {_budgetsEpuises}e fois";

                // Un tic qui part ET arrive au meme PC ne progresse pas : la
                // tache tourne sur place, elle n'attend pas son tour. Une
                // tache qui ne finit jamais ne meurt jamais, et son bloc de
                // contexte ne redescend pas — c'est ainsi que la zone des
                // taches monte jusqu'au reservoir (§AO). Le dire ici coute
                // trois lectures ; le deviner apres coup coute une partie.
                if (depart == Pc)
                {
                    var o = new System.Text.StringBuilder();
                    for (var k = Pc; k < Pc + 8; k++)
                        o.Append($"{Memory.ReadByte(k):X2} ");
                    m += $"\n    TOURNE SUR PLACE : ressource {Memory.ReadWord(Context - 0x10):X4}, "
                         + $"octets [{o.ToString().TrimEnd()}], "
                         + $"alloc {_allocPtr:X5}, {_contextesNes} contexte(s) nes";
                }

                _trace.Note(m);
                System.Console.Error.WriteLine(m);
            }
        }

        return steps;
    }

    /// <summary>
    /// L'étape en cours de la machine, relue par le chien de garde de la vue.
    /// Un gel ne dit rien de lui-même ; ce mot-là le situe.
    /// </summary>
    /// <summary>
    /// Ranger la chaîne d'affichage à l'insertion (<c>IMG:3F3A</c>), ou trier
    /// au tracé comme le portage le faisait avant.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Éteint par défaut, et pour une raison précise.</b> Ranger à
    /// l'insertion suppose qu'un enregistrement soit RE-rangé quand il bouge.
    /// Dans l'original c'est l'état <c>2</c> — « déplacé » — qui le demande,
    /// et rien ici ne le pose : <see cref="UpdateRecords"/> remet tous les
    /// états à zéro à chaque tic. Les profondeurs de la chaîne se figent donc
    /// à la naissance, et le groupe qui avance repeint dans un ordre périmé.
    /// </para>
    /// <para>
    /// Mesuré sur douze mille tics de jeu : allumé, <b>63 chaînes bouclées</b>
    /// et <b>11 360 paires en désordre</b> — plus un GEL au tic 6 451, quand
    /// <c>op_DC ccancall</c> tombe sur une boucle. Éteint : <b>zéro</b> des
    /// deux. Le tri au tracé n'est pas fidèle, mais il ne casse rien ; celui-ci
    /// est fidèle à moitié, ce qui est pire.
    /// </para>
    /// <para>
    /// <c>ISHAR_TRI=1</c> le rallume pour reprendre le travail.
    /// </para>
    /// </remarks>
    public bool TriALInsertion { get; set; } =
        Environment.GetEnvironmentVariable("ISHAR_TRI") == "1";

    public volatile string Etape = "";

    /// <summary>Adresse du dernier opcode ENTRÉ — pour situer un gestionnaire qui boucle.</summary>
    public volatile int DernierPc;

    /// <inheritdoc cref="DernierPc"/>
    public volatile int DernierOp;

    private long _maillonsAberrants;

    private int _collisionSignalee;
    private (int Alloc, int Pile, int Bp) _dernierContexte;

    /// <summary>Vrai si un contexte de tâche a empiété sur le réservoir.</summary>
    public bool TasSature => _collisionSignalee > 0;

    /// <summary>
    /// Combien de maillons de chaîne se sont révélés être autre chose qu'un
    /// enregistrement.
    /// </summary>
    public long MaillonsAberrants => _maillonsAberrants;

    /// <summary>
    /// Longueur COURANTE de la liste libre, mesuree en la parcourant.
    /// </summary>
    /// <remarks>
    /// <see cref="VerifierListeLibre"/> compare la longueur a ce qu'elle
    /// devrait etre et se tait des qu'il a parle une fois. Pour voir le
    /// reservoir se vider — et la liste d'affichage se figer avec lui — il faut
    /// la mesure BRUTE, a chaque releve. Rend l'oppose du compte parcouru si la
    /// chaine boucle ou sort du reservoir.
    /// </remarks>
    public int SondeLibres()
    {
        if (_recordsDebut == 0) return -1;
        var n = 0; var vus = new HashSet<int>();
        for (var r = _recordFreeHead; r != 0 && n < 4000; r = Memory.ReadWord(r + 4))
        { if (!vus.Add(r) || !DansLeReservoir(r)) return -n; n++; }
        return n;
    }

    /// <summary>Le pointeur d'avancement des contextes, <c>ss:[0BD8]</c>.</summary>
    public int SondeAlloc => _allocPtr;

    /// <summary>Enregistrements pris et pas encore rendus.</summary>
    public long SondeTenus => _recordsPris - _recordsRendus;

    /// <summary>
    /// Un maillon de chaîne d'enregistrements est-il plausible ?
    /// </summary>
    /// <remarks>
    /// <para>
    /// Dans l'original la question ne se pose pas : tout est de la mémoire, et
    /// les chaînes sont justes par construction. Ici un maillon aberrant ne
    /// peut venir que d'un défaut — et il ne reste pas où il est. Le champ
    /// <c>+4</c> sert À LA FOIS de chaînage de tâche et de chaînage de la liste
    /// libre : une valeur folle lue dans l'un finit rangée dans l'autre par
    /// <see cref="AllocateRecord"/>, et le réservoir entier est perdu.
    /// </para>
    /// <para>
    /// C'est ce qui s'est produit : au tic 6 612 la liste libre pointait sur
    /// <c>00060</c> — une entrée de la table d'objets — et quarante tics plus
    /// tard 350 enregistrements sur 503 étaient injoignables, le réservoir à
    /// sec, la création d'entités arrêtée, et l'exécution partie à la dérive.
    /// Refuser le maillon ne corrige pas la cause ; il l'empêche de tout
    /// emporter, et il la situe.
    /// </para>
    /// </remarks>
    private bool MaillonValide(int r)
    {
        if (r == 0 || DansLeReservoir(r))
            return true;

        if (_maillonsAberrants++ == 0)
            System.Console.Error.WriteLine(
                $"MAILLON ABERRANT tic {Tick} : {r:X5} hors du reservoir "
                + $"[{_recordsDebut:X5}..{_recordsFin:X5}], contexte {Context:X5}");

        _trace.Note($"maillon aberrant : {r:X5}");
        return false;
    }

    private bool _listeVerifiee;
    private int _libresInitiales;

    /// <summary>
    /// Compare la LONGUEUR de la liste libre à ce qu'elle devrait être, une
    /// fois par tic.
    /// </summary>
    /// <remarks>
    /// Le compte des prises et des rendus disait « 212 tenus sur 503 » alors
    /// que la liste libre était vide. Un compteur peut être juste et la
    /// structure fausse : il faut mesurer la structure elle-même. Le tic où
    /// les deux divergent est celui où le chaînage se casse, et c'est le seul
    /// endroit où il vaille la peine de chercher.
    /// </remarks>
    private void VerifierListeLibre()
    {
        if (_listeVerifiee || _recordsDebut == 0)
            return;

        var n = 0;
        var vus = new HashSet<int>();
        for (var r = _recordFreeHead; r != 0 && n < 4000; r = Memory.ReadWord(r + 4))
        {
            if (!vus.Add(r))
            {
                Signaler($"liste libre BOUCLEE sur {r:X5} apres {n} maillons");
                return;
            }

            if (!DansLeReservoir(r))
            {
                Signaler($"liste libre sort du reservoir : {r:X5} apres {n} maillons");
                return;
            }

            n++;
        }

        // La référence est la longueur MESURÉE au démarrage, pas une division :
        // les trois premiers enregistrements de la zone sont réservés, et un
        // écart constant de trois ferait crier le contrôle à chaque tic.
        if (_libresInitiales == 0)
            _libresInitiales = n + (int)(_recordsPris - _recordsRendus);

        var attendu = (int)(_libresInitiales - (_recordsPris - _recordsRendus));
        if (Math.Abs(n - attendu) > 3)
            Signaler($"liste libre de {n} maillons, {attendu} attendus "
                     + $"({_recordsPris} pris, {_recordsRendus} rendus)");

        void Signaler(string quoi)
        {
            _listeVerifiee = true;
            System.Console.Error.WriteLine($"LISTE LIBRE tic {Tick} : {quoi}");
            _trace.Note($"LISTE LIBRE : {quoi}");
        }
    }

    private bool _reservoirAudite;

    /// <summary>
    /// Recense les enregistrements quand la liste libre se vide, une seule
    /// fois.
    /// </summary>
    /// <remarks>
    /// Le compte disait « 212 tenus sur 503 » et la liste libre était pourtant
    /// vide : 291 enregistrements manquaient à l'appel. Compter les prises et
    /// les rendus ne suffisait donc pas — il faut aller voir où ils sont. Trois
    /// endroits sont possibles : la liste libre, la liste d'une tâche
    /// (<c>ctx-0x18</c>, chaînage <c>+4</c>), la chaîne d'un élément
    /// (<c>+6</c>). Ce qui n'est dans aucun est PERDU.
    /// </remarks>
    private void AuditReservoir()
    {
        if (_reservoirAudite)
            return;

        _reservoirAudite = true;

        var tous = new List<int>();
        for (var r = _recordsDebut + 2; r + RecordSize <= _recordsFin; r += RecordSize)
            tous.Add(r);

        var libres = new HashSet<int>();
        for (var r = _recordFreeHead; r != 0 && libres.Count < 4000; r = Memory.ReadWord(r + 4))
            if (!libres.Add(r))
                break;

        var taches = new HashSet<int>();
        var e = 0;
        for (var g = 0; g < 256; g++)
        {
            var ctx = Memory.ReadWord(Layout.ObjectTableOffset + e);
            if (ctx > 0x100)
                for (var r = Memory.ReadWord(ctx - 0x18); r != 0 && taches.Count < 4000;
                     r = Memory.ReadWord(r + 4))
                    if (!taches.Add(r))
                        break;

            e = Memory.ReadWord(Layout.ObjectTableOffset + e + 4);
            if (e == 0)
                break;
        }

        var elements = new HashSet<int>();
        foreach (var id in ElementIds)
        {
            var n = Memory.ReadWord(_rootContext + id + 2);
            for (var r = n == 0 ? 0 : Memory.ReadWord(n + 6);
                 r != 0 && elements.Count < 4000; r = Memory.ReadWord(r + 6))
                if (!elements.Add(r))
                    break;
        }

        var perdus = tous.Where(r => !libres.Contains(r) && !taches.Contains(r)
                                     && !elements.Contains(r)).ToList();

        System.Console.Error.WriteLine(
            $"RESERVOIR A SEC au tic {Tick} : {tous.Count} enregistrements — "
            + $"{libres.Count} libres, {taches.Count} dans une tache, "
            + $"{elements.Count} dans un element, {perdus.Count} PERDUS");
        if (perdus.Count > 0)
        {
            var etats = perdus.GroupBy(r => Memory.ReadByte(r))
                              .OrderByDescending(g => g.Count())
                              .Select(g => $"etat {g.Key:X2} × {g.Count()}");
            System.Console.Error.WriteLine("    perdus par etat : " + string.Join(", ", etats));
            System.Console.Error.WriteLine("    exemples : "
                + string.Join(" ", perdus.Take(6).Select(r => $"{r:X5}")));
        }

        _trace.Note($"RESERVOIR A SEC : {libres.Count} libres, {taches.Count} en tache, "
                    + $"{elements.Count} en element, {perdus.Count} perdus");
    }

    private int _recordsDebut, _recordsFin;

    /// <summary>Vrai si l'adresse tombe dans la zone des enregistrements.</summary>
    private bool DansLeReservoir(int a) => a >= _recordsDebut && a < _recordsFin;

    private long _recordsPris, _recordsRendus, _recordsCrete;

    /// <summary>
    /// Le réservoir d'enregistrements d'affichage : pris, rendus, et le plus
    /// grand nombre jamais tenu en même temps.
    /// </summary>
    /// <remarks>
    /// Il n'y en a que 500. Les épuiser arrête la création d'entités — et à
    /// partir de là plus rien n'est juste. C'est ce qui est arrivé au tic 1 904
    /// d'une partie jouée, neuf « plus d'enregistrements libres » d'affilée,
    /// puis une dérive de l'exécution. Un compteur qui monte sans jamais
    /// redescendre est une fuite ; le voir avant la panne demande de le
    /// regarder.
    /// </remarks>
    public (long Pris, long Rendus, long Crete) Enregistrements =>
        (_recordsPris, _recordsRendus, _recordsCrete);

    private long _budgetsEpuises;

    /// <summary>
    /// Combien de fois une tâche a consommé tout son budget de pas dans un
    /// tic. Zéro en marche normale ; au-delà, un script tourne à vide.
    /// </summary>
    public long BudgetsEpuises => _budgetsEpuises;

    // -- execution ------------------------------------------------------------

    /// <summary>Pointeur de pile de la VM : offset signé depuis <c>bp</c> (<c>es:[bp-0x0A]</c>).</summary>
    private short StackPointer
    {
        get => (short)Memory.ReadWord(Context + FieldStackPointer);
        set => Memory.WriteWord(Context + FieldStackPointer, (ushort)value);
    }

    /// <summary>
    /// <c>ss:[0C56]</c> — le pointeur de pile qu'un gestionnaire de tic rendra
    /// à sa tâche.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ce n'est <b>pas</b> <see cref="StackPointer"/>. L'original tient deux
    /// variables : <c>es:[bp-0x0A]</c> est la pile du corps en cours — celle
    /// que les opcodes d'appel <c>05</c>–<c>07</c> et <c>11</c> manipulent —
    /// et <c>ss:[0C56]</c> est celle que le gestionnaire rendra. Les opcodes
    /// <c>30</c>–<c>33</c> travaillent sur la seconde, et <b>seulement</b>
    /// hors du fil principal. <c>IMG:02814</c> les <b>compare</b>, ce qui
    /// suffit à prouver qu'elles sont distinctes.
    /// </para>
    /// <para>
    /// Un <c>cstart</c> exécuté depuis un gestionnaire réserve donc une case
    /// qui <b>survit au gestionnaire</b> : <c>IMG:02683</c> recopie
    /// <c>ss:[0C56]</c> — la valeur COURANTE, pas une sauvegarde — dans
    /// <c>es:[bp-0x0A]</c>. Le portage restaurait la valeur d'entrée et rendait
    /// la case ; le premier <c>cjsr</c> du fil principal écrivait alors
    /// par-dessus l'adresse de retour que <c>es:[bp-0x0C]</c> désigne encore.
    /// </para>
    /// <para>
    /// <b>Un seul champ, et aucune sauvegarde autour de la réentrance.</b>
    /// <c>IMG:0837D</c>, le cinquième appelant de la boucle, empile
    /// <c>ax</c>–<c>bp</c> mais pas <c>ss:[0C56]</c> : le global est réellement
    /// partagé au travers d'une réentrance, et le reproduire demande de ne rien
    /// sauver. Voir <c>master/re/AUDIT-ASM.md</c> §3.3 et §5.1.
    /// </para>
    /// </remarks>
    private short _pileGestionnaire;

    // Les trois chemins que le correctif de la pile des gestionnaires a
    // ouverts (commit 6604c36, PLAN §0 quater). Le banc `--boot` ne les
    // franchit JAMAIS — 1 209 453 pas identiques avant et apres — donc rien
    // n'y avait encore ete eprouve. Les compter en JOUANT est le seul moyen
    // de savoir si ce correctif est meme sur le chemin de ce qu'on debogue.
    private long _finsDeCorps, _cstartsHorsFil, _cleavesHorsFil;

    /// <summary>Les trois chemins hors du fil principal, et combien de fois franchis.</summary>
    public (long FinsDeCorps, long CstartsHorsFil, long CleavesHorsFil) HorsFilPrincipal =>
        (_finsDeCorps, _cstartsHorsFil, _cleavesHorsFil);

    /// <summary>Empile le compteur de programme — préambule des opcodes d'appel <c>05</c>–<c>07</c>.</summary>
    /// <summary>
    /// Le segment du code de la tâche courante (<c>bp-6</c>). Tout ce qu'une
    /// tâche range en 16 bits — adresse de retour, entrée de bloc — l'est
    /// relativement à <b>son</b> segment. Prendre celui du script principal
    /// marchait tant qu'une seule ressource était chargée près de lui ; une
    /// ressource lointaine déborde le mot.
    /// </summary>
    private int TaskBase => Memory.ReadWord(Context - 6) * MainImage.Paragraph;

    private void PushPc(int pc)
    {
        var sp = (short)(StackPointer - 2);
        StackPointer = sp;
        Memory.WriteWord(Context + sp, (ushort)(pc - TaskBase));
    }

    /// <summary>Dépile un compteur de programme — l'opcode de retour <c>11</c> (<c>IMG:2808</c>).</summary>
    private int PopPc()
    {
        var sp = StackPointer;
        var val = Memory.ReadWord(Context + sp);
        StackPointer = (short)(sp + 2);
        return TaskBase + val;
    }

    /// <summary>
    /// Clôt une requête d'entités : sentinelle, rembobinage, premier résultat.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Toute la famille — <c>cfindtyp</c>, <c>cneartyp</c>, <c>clistent</c>, … —
    /// se termine par <c>jmp 0x4BC4</c>. Ce point remet le curseur
    /// <c>ss:[0C80]</c> au début de la table (<c>ss:[1E7E]</c>) puis tombe dans
    /// <c>IMG:4B8F</c>, qui est aussi <c>csuccent</c> : il rend le mot pointé et
    /// n'avance que si ce mot n'est pas négatif.
    /// </para>
    /// <para>
    /// Le drapeau <c>ss:[0C96]</c> est remis à zéro au passage : il ne vaut que
    /// pour la requête qui suit son <c>callentity</c>.
    /// </para>
    /// </remarks>
    private void CloreRequete(bool eteintCollecte = true)
    {
        // La sentinelle ne va QUE dans la table principale : ni IMG:4D0A, ni
        // IMG:5100, ni IMG:5150 ne touchent la jumelle. La case correspondante
        // garde donc ce qu'une requête plus ancienne y avait laissé — et c'est
        // précisément cette case que `cfindmat` relit (IMG:50E5).
        _queryResults.Add(0xFFFF);
        if (eteintCollecte)
            _queryAll = false;                    // IMG:5155
        _queryPos = 0;                            // IMG:4BC4
        Dx = (short)_queryResults[0];             // IMG:4B8F
        if (Dx >= 0)
            _queryPos++;
    }

    /// <summary>Ajoute un résultat et sa valeur jumelle à la table de requête.</summary>
    private void AjouterResultat(ushort entree, short valeur = 0)
    {
        _queryResults.Add(entree);
        PoserValeurJumelle(_queryResults.Count - 1, valeur);
    }

    /// <summary>Écrit une case de la table jumelle, en l'étendant si besoin.</summary>
    private void PoserValeurJumelle(int rang, short valeur)
    {
        while (_queryValues.Count <= rang)
            _queryValues.Add(0);
        _queryValues[rang] = valeur;
    }

    /// <summary>Lit une case de la table jumelle — zéro si elle n'a jamais servi.</summary>
    private short ValeurJumelle(int rang) =>
        rang >= 0 && rang < _queryValues.Count ? _queryValues[rang] : (short)0;

    // =====================================================================
    //  La recherche de contact — IMG:4BDD
    // =====================================================================
    //
    //  Neuf opcodes y aboutissent : `ctstmov` (53), `ctstset` (54),
    //  `cftstmov` (55), `cftstset` (56), `cvtstmov` (8E), `cvftstmov` (8F),
    //  `cwtstmov` (A3), `cwftstmov` (A4) et `ctstform` (A5). Chacun ne fait
    //  que remplir six mots de travail — la position visée `ss:[0C6A/6C/6E]`,
    //  le miroir `ss:[0C70]`, la forme `ss:[0C72]`, le masque `ss:[0C74]` —
    //  puis `call 0x4BDD` et `jmp 0x4BC4`. Ils ne diffèrent QUE par la façon
    //  dont ils obtiennent ces six mots.
    //
    //  Les treize autres de la famille (`cnearent`, `cviewent`, `capproach`…)
    //  passent ailleurs : `IMG:5600`, `52CD`, `5533`, `536C`, `5292`, `50DB`,
    //  `548F`, `5454`, `67C1`/`6813`. Ils ne se déduisent pas de celle-ci.

    /// <summary>
    /// <c>IMG:4BF9</c> — la table des FORMES d'un bloc de script.
    /// </summary>
    /// <remarks>
    /// L'en-tête pointé par <c>bloc[+0x0E]</c> est un petit répertoire : son
    /// mot <c>+0</c> mène à la table des ENTRÉES, de pas 4, celle que
    /// <see cref="ResolveBlock"/> emprunte ; son double-mot <c>+6</c> mène à
    /// la table des formes, de pas 2, et c'est celle-ci. Les deux
    /// déplacements sont relatifs à l'en-tête lui-même.
    /// <para>
    /// <c>IMG:4BFD</c> lit <c>bloc[+0x0E]</c> sur SEIZE bits alors que
    /// <c>IMG:485A</c>, qui atteint le même en-tête, le lit sur trente-deux
    /// (<c>+0x0E</c> et <c>+0x10</c>). On garde ici la lecture courte : c'est
    /// celle que fait le binaire par ce chemin.
    /// </para>
    /// </remarks>
    private int TableFormes(int ctx)
    {
        var blk = Memory.ReadFarPointer(ctx + FieldScriptBlock);
        var t = blk + Memory.ReadWord(blk + 0x0E);        // IMG:4BFD — 16 bits
        return t + Memory.ReadWord(t + 6)                 // IMG:4C02/4C05 — 32 bits
                 + Memory.ReadWord(t + 8) * 0x10000;
    }

    /// <summary>
    /// La même table, par le chemin qui lit <c>bloc[+0x0E]</c> sur trente-deux
    /// bits — <c>IMG:485A</c> et <c>IMG:4FEC</c>.
    /// </summary>
    private int TableFormesLongue(int ctx)
    {
        var blk = Memory.ReadFarPointer(ctx + FieldScriptBlock);
        var t = blk + Memory.ReadWord(blk + 0x0E)
                    + Memory.ReadWord(blk + 0x10) * 0x10000;
        return t + Memory.ReadWord(t + 6)
                 + Memory.ReadWord(t + 8) * 0x10000;
    }

    /// <summary>
    /// <c>IMG:4C36</c> — la forme d'indice <paramref name="indice"/> dans la
    /// table <paramref name="table"/>. Le binaire ne borne pas l'indice ; on le
    /// borne, pour que l'erreur dise d'où elle vient.
    /// </summary>
    private int FormeDeLaTable(int table, short indice)
    {
        var a = table + 2 * indice;
        if (indice < 0 || a + 2 > Memory.Size)
            throw new InvalidDataException(
                $"forme {indice} hors de la table {table:X5} (IMG:4BDD)");

        return table + Memory.ReadWord(a);
    }

    /// <summary>
    /// <c>cs:0x6866</c> — les vingt-six directions du moteur, prises quand la
    /// tâche n'a pas son propre jeu de vecteurs (<c>IMG:680A</c>). Le premier
    /// octet est un compte MOINS UN ; suivent des triplets d'octets signés.
    /// C'est le cube 3 × 3 × 3 privé de son centre : les huit du plan, puis les
    /// neuf qui montent, puis les neuf qui descendent.
    /// </summary>
    private static readonly sbyte[] VecteursGraves =
    [
        0x19,
         1,  0,  0,   1,  1,  0,   0,  1,  0,  -1,  1,  0,
        -1,  0,  0,  -1, -1,  0,   0, -1,  0,   1, -1,  0,
         1,  0,  1,   1,  1,  1,   0,  1,  1,  -1,  1,  1,
        -1,  0,  1,  -1, -1,  1,   0, -1,  1,   1, -1,  1,
         0,  0,  1,
         1,  0, -1,   1,  1, -1,   0,  1, -1,  -1,  1, -1,
        -1,  0, -1,  -1, -1, -1,   0, -1, -1,   1, -1, -1,
         0,  0, -1,
    ];

    /// <summary>
    /// <c>IMG:6FF2</c> — la comparaison de chaînes du moteur. Deux
    /// particularités qu'un <c>CompareOrdinal</c> ne rend pas.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>La différence se calcule sur un OCTET</b> (<c>IMG:7026</c> :
    /// <c>sub al, ss:[si-1]</c>), et les branchements qui la lisent sont
    /// signés. Deux caractères dont l'écart dépasse 127 se comparent donc à
    /// l'envers.
    /// </para>
    /// <para>
    /// <b>Une chaîne gauche épuisée vaut ÉGALITÉ.</b> <c>IMG:7016</c> teste
    /// l'octet de <c>ss:[0C5A]</c> avant de soustraire : s'il est nul, la
    /// routine rend « égal » sans regarder plus loin. « A » comparé à « AB »
    /// est donc égal — mais « AB » comparé à « A » ne l'est pas.
    /// </para>
    /// </remarks>
    private static int ComparerChaines(string gauche, string droite)
    {
        for (var i = 0; ; i++)
        {
            var a = i < droite.Length ? droite[i] : '\0';     // ss:[0C58]
            var b = i < gauche.Length ? gauche[i] : '\0';     // ss:[0C5A]
            if (b != a)                                       // IMG:7006
                return b == '\0' ? 0                          // IMG:7016
                                 : (sbyte)(byte)(b - a);      // IMG:7022
            if (b == '\0')                                    // IMG:700A
                return 0;
        }
    }

    /// <summary>Range deux bornes dans l'ordre croissant (<c>xchg</c> de <c>IMG:4E0D</c>).</summary>
    private static void Ranger(ref short bas, ref short haut)
    {
        if (haut > bas)
            return;
        (bas, haut) = (haut, bas);
    }

    /// <summary>
    /// Lit les six coordonnées d'une forme FEUILLE, en octets ou en mots selon
    /// son type (<c>IMG:4D66</c> / <c>IMG:4DC0</c>).
    /// </summary>
    private (short X0, short Y0, short Z0, short X1, short Y1, short Z1) BoiteBrute(int f, int type)
    {
        var s = f + 4;                                    // en-tête + masque
        return type == 0
            ? (Memory.ReadSByte(s), Memory.ReadSByte(s + 1), Memory.ReadSByte(s + 2),
               Memory.ReadSByte(s + 3), Memory.ReadSByte(s + 4), Memory.ReadSByte(s + 5))
            : (Memory.ReadShort(s), Memory.ReadShort(s + 2), Memory.ReadShort(s + 4),
               Memory.ReadShort(s + 6), Memory.ReadShort(s + 8), Memory.ReadShort(s + 10));
    }

    /// <summary>
    /// <c>IMG:4BDD</c> — quelles entités du même lieu toucheraient le mobile
    /// s'il occupait la position visée.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Une forme est un ARBRE : son mot d'en-tête porte le type dans l'octet
    /// bas et, quand le bit 7 de celui-ci est mis, un nombre d'enfants dans
    /// l'octet haut ; les enfants sont des indices dans la même table, les
    /// négatifs étant sautés (<c>IMG:4D26</c>). Une feuille porte un masque
    /// (mot <c>+2</c>) puis six coordonnées : un coin, puis une étendue.
    /// </para>
    /// <para>
    /// La recherche croise chaque feuille du mobile avec chaque feuille du
    /// candidat (<c>IMG:4D58</c> tombe dans <c>IMG:4E58</c>, qui échange
    /// <c>ds</c>/<c>es</c> et <c>si</c>/<c>di</c> pour rejouer la même boucle
    /// sur l'autre arbre). Seules les feuilles du CANDIDAT sont filtrées par
    /// le masque ; celles du mobile ne le sont pas.
    /// </para>
    /// <para>
    /// Le miroir négarge l'abscisse — le coin ET l'étendue — avant l'ajout de
    /// la position. Celui du mobile est l'octet <c>ss:[0C70]</c> que le
    /// gestionnaire a copié de <c>bp-3</c> ; celui du candidat est lu sur le
    /// candidat lui-même (<c>es:[di-3]</c>).
    /// </para>
    /// </remarks>
    private void RechercherContact(short x, short y, short z, byte miroir, short forme)
    {
        _queryResults.Clear();

        if (forme < 0)                                    // IMG:4BF2 — pas de forme, pas de contact
        {
            CloreRequete(false);
            return;
        }

        var tMobile = TableFormes(Context);               // ss:[0C82]
        var fMobile = FormeDeLaTable(tMobile, forme);     // ss:[0B3E]
        _candidatsContact = _chaineContact = _formesContact = 0;

        var table = Layout.ObjectTableOffset;             // ss:[0BD2]
        var lieu = Memory.ReadWord(Context + 6);
        var entree = 0;
        while (true)
        {
            var ctx = Memory.ReadWord(table + entree);
            var forme2 = ctx == 0 ? (short)-1 : Memory.ReadShort(ctx - 0x1A);
            if (ctx != 0 && ctx != Context)
            {
                _chaineContact++;                         // diagnostic : longueur de la chaîne
                if (forme2 >= 0)
                    _formesContact++;                     // ...et combien portent une forme
            }

            if (ctx != 0 && ctx != Context                // IMG:4C6F — jamais soi-même
                && forme2 >= 0                            // IMG:4C67 — encore faut-il une forme
                && Memory.ReadWord(ctx + 6) == lieu)      // IMG:4C61 — et le même lieu
            {
                _candidatsContact++;
                var tCand = TableFormes(ctx);             // ss:[0C86]
                var fCand = FormeDeLaTable(tCand, forme2);

                if (Toucher(fMobile, tMobile, fCand, tCand, ctx, x, y, z, miroir))
                {
                    AjouterResultat((ushort)entree, (short)_valeurContact);   // IMG:4CE6
                    if (!_queryAll)                       // IMG:4CFF — sans `callentity`, un seul
                        break;
                }
            }

            entree = Memory.ReadWord(table + entree + 4);
            if (entree == 0)
                break;
        }

        // IMG:4D0A pose la sentinelle et le gestionnaire saute en IMG:4BC4.
        // Aucun des neuf sites qui éteignent `ss:[0C96]` n'est sur ce chemin :
        // le drapeau de `callentity` SURVIT à un test de déplacement.
        CloreRequete(false);
    }

    /// <summary>
    /// <c>IMG:5600</c> — l'entité est-elle à portée, et dans le cône de vue ?
    /// </summary>
    /// <remarks>
    /// <para>
    /// Les trois écarts se calculent sur SEIZE bits (<c>sub ax, es:[bp]</c>),
    /// puis leurs carrés s'additionnent sur trente-deux (<c>imul</c> +
    /// <c>adc</c>). La portée, elle, vient d'un <c>mul</c> — non signé.
    /// </para>
    /// <para>
    /// Quand <c>ss:[0C76]</c> est nul, la distance suffit. Sinon
    /// (<c>IMG:568D</c>) le produit scalaire de l'écart par le vecteur propre
    /// de la tâche (<c>bp+9/0A/0B</c>, octets signés) est multiplié par
    /// <c>ss:[0C7C]</c> et comparé au carré de la distance : c'est un cône, pas
    /// une sphère. Seuls les trente-deux bits bas du produit comptent.
    /// </para>
    /// <para>
    /// <c>ss:[0B20]</c>, que <c>IMG:4BDD</c> laisse derrière lui, est ÉCRASÉ
    /// ici (<c>IMG:56D5</c> y range le mot haut d'un produit). L'asymétrie
    /// « octets seuls » du §AI n'a donc pas ce lecteur-là ; à ce jour elle n'en
    /// a aucun.
    /// </para>
    /// </remarks>
    private bool DansLaPortee(int ctx, out int d2)
    {
        var dx = (short)(Memory.ReadWord(ctx) - Memory.ReadWord(Context));
        var dy = (short)(Memory.ReadWord(ctx + 2) - Memory.ReadWord(Context + 2));
        var dz = (short)(Memory.ReadWord(ctx + 4) - Memory.ReadWord(Context + 4));
        d2 = dx * dx + dy * dy + dz * dz;                 // IMG:5614..564A

        // IMG:5662 et IMG:56FB comparent DEUX MOTS : le haut au signe, le bas
        // sans. Ce n'est pas tout à fait une comparaison de 32 bits signés, et
        // la portée sort d'un `mul` non signé — d'où la forme littérale.
        static bool Depasse(int gauche, int droite) =>
            (short)(gauche >> 16) > (short)(droite >> 16)
            || ((short)(gauche >> 16) == (short)(droite >> 16)
                && (ushort)gauche > (ushort)droite);

        if (Depasse(d2, unchecked((int)_portee2)))
            return false;
        if (!_modeVue)                                    // IMG:566C
            return true;

        var p = Memory.ReadSByte(Context + 9) * dx        // IMG:568D
              + Memory.ReadSByte(Context + 0x0A) * dy
              + Memory.ReadSByte(Context + 0x0B) * dz;
        return !Depasse(d2, unchecked((int)((uint)p * _cone)));   // IMG:56CC..5703
    }

    /// <summary>
    /// <c>IMG:5292</c> / <c>536C</c> / <c>5454</c> — la boucle commune des sept
    /// recherches par distance : <c>cnearent</c>, <c>cnearmat</c>,
    /// <c>cneartyp</c>, <c>cnearcla</c>, <c>cviewent</c>, <c>cviewmat</c>,
    /// <c>cviewtyp</c>, <c>cviewcla</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Trois filtres seulement les séparent : la matière (<c>IMG:4FD0</c>), la
    /// ressource (<c>es:[di-0x10]</c>) ou la classe (<c>es:[di+0x0C]</c>). Le
    /// reste — même lieu, pas soi, <c>IMG:5600</c>, puis le tri — est identique
    /// au mot près dans les trois copies.
    /// </para>
    /// <para>
    /// Sans <c>callentity</c>, une seule case : le gestionnaire n'y garde que
    /// le plus proche, et à distance égale il garde le PREMIER (<c>jae</c> fait
    /// sauter l'égalité). Avec le drapeau, il les garde tous puis
    /// <c>IMG:51E0</c> les trie — un tri à bulles, donc STABLE : d'où
    /// <c>OrderBy</c> et non <c>List.Sort</c>.
    /// </para>
    /// <para>
    /// Aucune de ces boucles n'écrit la table jumelle. Les distances vont dans
    /// une table à part (<c>ss:[0x2480]</c>) qui ne sert qu'au tri.
    /// </para>
    /// </remarks>
    private int RechercheParDistance(Func<int, bool> retenir, bool exclureSoi)
    {
        _queryResults.Clear();
        var trouves = new List<(int Dist, ushort Entree)>();
        var table = Layout.ObjectTableOffset;
        var entree = 0;
        while (true)
        {
            var ctx = Memory.ReadWord(table + entree);
            if (ctx != 0
                && (!exclureSoi || ctx != Context)
                && Memory.ReadWord(ctx + 6) == Memory.ReadWord(Context + 6)
                && retenir(ctx)
                && DansLaPortee(ctx, out var d2))
                trouves.Add((d2, (ushort)entree));

            entree = Memory.ReadWord(table + entree + 4);
            if (entree == 0)
                break;
        }

        var ordre = trouves.OrderBy(t => t.Dist).ToList();     // IMG:51E0 — tri stable
        if (!_queryAll && ordre.Count > 1)
            ordre.RemoveRange(1, ordre.Count - 1);
        foreach (var t in ordre)
            _queryResults.Add(t.Entree);                       // sans la jumelle

        CloreRequete();
        return ordre.Count;
    }

    /// <summary>
    /// <c>IMG:4FD0</c> — cette entité porte-t-elle une forme dont le masque
    /// croise <c>ss:[0C74]</c> ? Aucune géométrie : ni position, ni boîte, ni
    /// lieu. C'est la question de <c>cfindmat</c> et de <c>cnearmat</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La routine emprunte le même arbre que <see cref="Toucher"/> — même
    /// en-tête, même masque en <c>+2</c> — mais avec la table longue
    /// (<c>IMG:4FEC</c> lit <c>bloc[+0x0E]</c> sur trente-deux bits).
    /// </para>
    /// <para>
    /// <b>Et avec deux aiguillages qui ne s'accordent pas.</b> À la racine,
    /// <c>IMG:504D</c> teste l'octet BAS (<c>84 db</c>, <c>test bl,bl</c>) et
    /// prend le groupe quand il est négatif — la convention de
    /// <c>IMG:4BDD</c>. Chez les enfants, <c>IMG:50A9</c> teste le MOT ENTIER
    /// (<c>85 c0</c>) et prend le groupe quand il est <b>positif</b>
    /// (<c>79 c3</c>, <c>jns</c>). Les données tranchent : une feuille réelle a
    /// pour en-tête <c>0000</c> — les six niveaux de détail de <c>LOUP.IO</c>
    /// en témoignent — donc un mot positif. Un enfant-feuille part donc chez
    /// l'itérateur de groupe, qui lit un compte nul et rend « rien ». Le défaut
    /// est dans <c>START.EXE</c> ; on le reproduit tel quel.
    /// </para>
    /// </remarks>
    private bool PorteLaMatiere(int ctx)
    {
        var forme = Memory.ReadShort(ctx - 0x1A);
        if (forme < 0 || ctx == Context)                  // IMG:4FDD / IMG:4FE4
            return false;

        var table = TableFormesLongue(ctx);
        var f = FormeDeLaTable(table, forme);
        var entete = Memory.ReadWord(f);

        // IMG:504D — à la racine, l'octet bas.
        return (entete & 0x80) != 0
            ? Groupe(f, 0)
            : Feuille(f);

        bool Feuille(int adr)                             // IMG:50AD
        {
            _valeurContact = Memory.ReadWord(adr + 2);    // ss:[0C7E]
            return (_valeurContact & _masqueContact) != 0;
        }

        bool Groupe(int adr, int niveau)                  // IMG:5070
        {
            if (niveau > 32)
                return false;

            for (var k = 0; k < Memory.ReadWord(adr) >> 8; k++)
            {
                var enfant = Memory.ReadShort(adr + 2 + 2 * k);
                if (enfant < 0)                           // IMG:5082
                    continue;

                // IMG:5099 puis IMG:50A9 : le MOT, et le groupe quand il est
                // POSITIF. Voir la remarque ci-dessus.
                var e = FormeDeLaTable(table, enfant);
                if ((short)Memory.ReadWord(e) >= 0 ? Groupe(e, niveau + 1) : Feuille(e))
                    return true;
            }

            return false;
        }
    }

    /// <summary>Croise l'arbre de formes du mobile avec celui du candidat.</summary>
    private bool Toucher(int fMobile, int tMobile, int fCand, int tCand, int ctxCand,
                         short x, short y, short z, byte miroir)
    {
        short bx0 = 0, by0 = 0, bz0 = 0, bx1 = 0, by1 = 0, bz1 = 0;

        // -- l'arbre du CANDIDAT : IMG:4E63 / 4E6D / 4E8F / 4E9F -------------
        bool Candidat(int f, int niveau)
        {
            if (niveau > 32)
                return false;                             // garde-fou : le binaire n'en a pas

            var entete = Memory.ReadWord(f);
            if ((entete & 0x80) != 0)                     // IMG:4E6D — un groupe
            {
                for (var k = 0; k < entete >> 8; k++)
                {
                    var enfant = Memory.ReadShort(f + 2 + 2 * k);
                    if (enfant >= 0                       // IMG:4E79 — les négatifs sont sautés
                        && Candidat(FormeDeLaTable(tCand, enfant), niveau + 1))
                        return true;
                }

                return false;
            }

            var type = entete & 0xFF;
            if (type > 1)                                 // IMG:4EAC
                return false;

            var m = Memory.ReadWord(f + 2);               // IMG:4EAF / 4F15 — le masque
            if ((m & _masqueContact) == 0)
                return false;
            if (type == 0)
                _formeCourante = (short)(m & _masqueContact);   // IMG:4EBA — pas la branche en MOTS
            _valeurContact = m;                           // ss:[0C7E]

            var (lx, ly, lz, hx, hy, hz) = BoiteBrute(f, type);
            if (Memory.ReadByte(ctxCand - 3) != 0)        // IMG:4ED1 — le miroir du candidat
            {
                lx = (short)-lx;
                hx = (short)-hx;
            }

            lx += (short)Memory.ReadWord(ctxCand);        // IMG:4EDA — sa propre position
            ly += (short)Memory.ReadWord(ctxCand + 2);
            lz += (short)Memory.ReadWord(ctxCand + 4);
            hx += lx;
            hy += ly;
            hz += lz;

            Ranger(ref ly, ref hy);                       // IMG:4F6E — l'ordonnée d'abord
            if (hy < by0 || ly > by1)
                return false;
            Ranger(ref lz, ref hz);
            if (hz < bz0 || lz > bz1)
                return false;
            Ranger(ref lx, ref hx);
            return hx >= bx0 && lx <= bx1;                // IMG:4FC9 — `cmp sp,1` : trouvé
        }

        // -- l'arbre du MOBILE : IMG:4CCB / 4D26 / 4D48 / 4D58 ---------------
        bool Mobile(int f, int niveau)
        {
            if (niveau > 32)
                return false;

            var entete = Memory.ReadWord(f);
            if ((entete & 0x80) != 0)                     // IMG:4D26
            {
                for (var k = 0; k < entete >> 8; k++)
                {
                    var enfant = Memory.ReadShort(f + 2 + 2 * k);
                    if (enfant >= 0
                        && Mobile(FormeDeLaTable(tMobile, enfant), niveau + 1))
                        return true;
                }

                return false;
            }

            var type = entete & 0xFF;
            if (type > 1)                                 // IMG:4D63
                return false;

            if (type == 0)
                _formeCourante = (short)entete;           // IMG:4D66 — ici c'est l'EN-TÊTE

            var (lx, ly, lz, hx, hy, hz) = BoiteBrute(f, type);
            if (miroir != 0)                              // IMG:4D76 / 4DA1
            {
                lx = (short)-lx;
                hx = (short)-hx;
            }

            lx += x;                                      // IMG:4D80 — la position VISÉE
            ly += y;
            lz += z;
            hx += lx;
            hy += ly;
            hz += lz;

            Ranger(ref ly, ref hy);                       // IMG:4E0D
            Ranger(ref lz, ref hz);
            Ranger(ref lx, ref hx);
            bx0 = lx; by0 = ly; bz0 = lz;                 // ss:[0C8A/8C/8E]
            bx1 = hx; by1 = hy; bz1 = hz;                 // ss:[0C90/92/94]

            return Candidat(fCand, 0);                    // IMG:4E58 — l'échange ds/es
        }

        return Mobile(fMobile, 0);
    }

    /// <summary>
    /// <c>IMG:4856</c> — la forme d'indice <paramref name="indice"/> dans la
    /// table du bloc courant.
    /// </summary>
    /// <remarks>
    /// Même en-tête que <see cref="TableFormes"/>, mais ce chemin-ci lit le
    /// déplacement <c>bloc[+0x0E]</c> sur trente-deux bits (<c>+0x0E</c> bas,
    /// <c>+0x10</c> haut). L'écart avec <c>IMG:4BFD</c> est dans le binaire,
    /// pas dans le portage.
    /// </remarks>
    private int FormeParIndex(short indice) =>
        FormeDeLaTable(TableFormesLongue(Context), indice);   // IMG:4856

    /// <summary>
    /// <c>IMG:48CC</c> — évalue un indice de forme et rend le CENTRE de sa
    /// boîte : le coin plus la demi-étendue, sur chacun des trois axes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Trois dispositions selon le type de la forme. Type 0 : six octets
    /// signés à <c>+4</c> (<c>IMG:492C</c>). Type 1 : six mots à <c>+4</c>,
    /// mais coin et étendue séparés — le coin à <c>+4</c>, l'étendue à
    /// <c>+0x0A</c> (<c>IMG:4901</c>). Type 2 et au-delà : trois mots à
    /// <c>+2</c> et rien à y ajouter (<c>IMG:48E3</c>). Un GROUPE est une
    /// erreur fatale n° 0x14 (<c>IMG:4961</c>) ; ici on rend le vecteur nul.
    /// </para>
    /// <para>
    /// Le miroir ne s'applique qu'aux ressources de version <c>0x15</c> ou
    /// plus (<c>IMG:48EE</c> compare l'octet 5 de l'en-tête de la ressource,
    /// recopié en <c>bp-0x2E</c>). Les plus anciennes gardent leur abscisse.
    /// </para>
    /// </remarks>
    private (short X, short Y, short Z) VecteurForme(ref int p)
    {
        var f = FormeParIndex(Evaluate(ref p));           // IMG:48CC — un opérande
        var type = Memory.ReadByte(f);
        short vx, vy, vz;

        if ((sbyte)type < 0)
        {
            // IMG:4961 : `mov ax, 0x14 ; jmp 0x8468`. Ce n'est pas un cas
            // ignoré, c'est une ERREUR FATALE — le moteur s'arrête. Rendre un
            // vecteur nul et continuer serait précisément le défaut du §AB :
            // une branche où l'original s'arrête et où nous poursuivons, que
            // le différentiel ne verrait jamais puisqu'aucun script franchi ne
            // l'emprunte.
            throw new InvalidDataException(
                "erreur 0x14 : IMG:48CC a reçu une forme composite (IMG:4961)");
        }

        if (type >= 2)                                    // IMG:48E3
        {
            vx = Memory.ReadShort(f + 2);
            vy = Memory.ReadShort(f + 4);
            vz = Memory.ReadShort(f + 6);
        }
        else if (type == 1)                               // IMG:4901
        {
            vx = (short)(Memory.ReadShort(f + 4) + (Memory.ReadShort(f + 0x0A) >> 1));
            vy = (short)(Memory.ReadShort(f + 6) + (Memory.ReadShort(f + 0x0C) >> 1));
            vz = (short)(Memory.ReadShort(f + 8) + (Memory.ReadShort(f + 0x0E) >> 1));
        }
        else                                              // IMG:492C
        {
            vx = (short)(Memory.ReadSByte(f + 4) + (Memory.ReadSByte(f + 7) >> 1));
            vy = (short)(Memory.ReadSByte(f + 5) + (Memory.ReadSByte(f + 8) >> 1));
            vz = (short)(Memory.ReadSByte(f + 6) + (Memory.ReadSByte(f + 9) >> 1));
        }

        if (Memory.ReadSByte(Context - 0x2E) >= 0x15      // IMG:48EE — version de la ressource
            && Memory.ReadByte(Context - 3) != 0)
            vx = (short)-vx;

        return (vx, vy, vz);
    }

    /// <summary>Exécute une instruction, et en rend le libellé.</summary>
    private int Advance(int p, byte op, OpcodeInfo info, out string text)
    {
        switch (op)
        {
            // -- appels : lodsb/lodsw(/inc si), push si, si += deplacement -----
            case 0x05:
            {
                var d = Memory.ReadSByte(p++);
                PushPc(p);
                text = $"appel {p + d:X5}";
                return p + d;
            }
            case 0x06:
            {
                var d = (short)Memory.ReadWord(p);
                p += 2;
                PushPc(p);
                text = $"appel {p + d:X5}";
                return p + d;
            }
            case 0x07:
            {
                var d = (short)Memory.ReadWord(p);
                p += 3;                                   // lodsw puis inc si
                PushPc(p);
                text = $"appel {p + d:X5}";
                return p + d;
            }

            // -- sauts inconditionnels ----------------------------------------
            case 0x08:
            {
                var d = Memory.ReadSByte(p++);
                text = $"saut {p + d:X5}";
                return p + d;
            }
            case 0x09:
            {
                var d = (short)Memory.ReadWord(p);
                p += 2;
                text = $"saut {p + d:X5}";
                return p + d;
            }
            case 0x0A:
            {
                var d = (short)Memory.ReadWord(p);
                p += 3;
                text = $"saut {p + d:X5}";
                return p + d;
            }

            // -- retour (IMG:2808) : depile si --------------------------------
            case 0x11:
            {
                // IMG:02814 — dans un gestionnaire, un `ret` sur pile vide
                // n'est pas un retour : c'est la FIN du corps. L'original
                // compare `es:[bp-0x0A]` a `ss:[0C56]` et saute en IMG:2D94
                // quand rien n'a ete empile depuis l'entree.
                if (!InMainThread && StackPointer >= _pileGestionnaire)
                {
                    _finsDeCorps++;
                    text = "op_11 fin du corps du gestionnaire";
                    throw new FinDeCorps(p);
                }

                var next = PopPc();
                text = $"retour {next:X5}";
                return next;
            }

            // -- appel de sous-routine a UNE case (IMG:2744/2749/27B9) -------
            // `cstart` n'est pas un `cjsr` : il n'y a qu'une seule adresse de
            // retour en attente, retenue par son emplacement dans la pile de la
            // tache (`bp-0x0C`, zero = aucune). Un second `cstart` alors que la
            // premiere est en cours ne rempile pas — il revient au meme point.
            //
            // Depuis un GESTIONNAIRE (avant/apres tic), c'est autre chose : le
            // point de reprise ecrit n'est pas le sien mais celui du FIL
            // PRINCIPAL (`bp-8`), qu'il redirige, et il reveille la tache. C'est
            // le mecanisme par lequel un superviseur fait avancer sa scene.
            case 0x30 or 0x31 or 0x32:
            {
                int saut;
                switch (op)
                {
                    case 0x30: saut = Memory.ReadSByte(p); p += 1; break;
                    case 0x31: saut = (short)Memory.ReadWord(p); p += 2; break;
                    default:   saut = (short)Memory.ReadWord(p); p += 3; break;
                }

                var caseRetour = (short)Memory.ReadWord(Context - 0x0C);

                if (InMainThread)                         // IMG:2794
                {
                    if (caseRetour == 0)
                    {
                        var sp = (short)(StackPointer - 2);
                        StackPointer = sp;
                        Memory.WriteWord(Context - 0x0C, (ushort)sp);
                        Memory.WriteWord(Context + sp, (ushort)(p - TaskBase));
                    }
                    else
                    {
                        StackPointer = caseRetour;
                    }

                    text = $"op_{op:X2} appel {p + saut:X5}";
                    return p + saut;
                }

                _cstartsHorsFil++;

                // IMG:2752 — depuis un gestionnaire : le fil principal reprendra
                // a la cible, et la tache est reveillee (bp-4 et bp-1 a 1).
                //
                // La case se prend sur `ss:[0C56]` et JAMAIS sur `es:[bp-0x0A]`
                // (IMG:02759..02765) : c'est ce qui la fait survivre au
                // gestionnaire. Voir _pileGestionnaire.
                if (caseRetour == 0)
                {
                    var sp = (short)(_pileGestionnaire - 2);   // IMG:02759
                    _pileGestionnaire = sp;                    // IMG:02765
                    Memory.WriteWord(Context - 0x0C, (ushort)sp);
                    Memory.WriteWord(Context + sp, Memory.ReadWord(Context - 8));
                }
                else
                {
                    _pileGestionnaire = caseRetour;            // IMG:0277A
                }

                Memory.WriteWord(Context - 8, (ushort)(p + saut - TaskBase));
                Memory.WriteByte(Context - 4, 1);         // IMG:2789
                Memory.WriteByte(Context - 1, 1);
                text = $"op_{op:X2} redirige le fil principal vers {p + saut:X5}";
                return p;
            }

            // -- retour de `cstart` (IMG:27BD) --------------------------------
            // Sans case retenue, `cleave` se comporte en `cret` (IMG:2808).
            case 0x33:
            {
                var caseRetour = (short)Memory.ReadWord(Context - 0x0C);
                if (caseRetour == 0)
                {
                    var retourPile = PopPc();
                    text = $"op_33 retour {retourPile:X5}";
                    return retourPile;
                }

                Memory.WriteWord(Context - 0x0C, 0);
                var retour = Memory.ReadWord(Context + caseRetour);

                if (InMainThread)
                {
                    StackPointer = (short)(caseRetour + 2);    // IMG:027FD
                    text = $"op_33 retour {TaskBase + retour:X5}";
                    return TaskBase + retour;
                }

                _cleavesHorsFil++;
                _pileGestionnaire = (short)(caseRetour + 2);   // IMG:027E0
                Memory.WriteWord(Context - 8, (ushort)retour);
                text = "op_33 rend la main au fil principal";
                return p;
            }

            // -- table de branchement triee (IMG:5738) ------------------------
            // Quatre octets par entree : une CLE puis un deplacement. Les cles
            // sont croissantes, ce dont le gestionnaire profite — des qu'une
            // cle depasse la valeur cherchee, il abandonne et saute le reste.
            // Ne pas brancher laissait le script prendre le chemin par defaut,
            // et c'est ainsi que le menu de langue ne repondait a rien.
            case 0x2E:
            {
                var v = Evaluate(ref p);
                var nombre = Memory.ReadByte(p++) + 1;    // IMG:573F : inc ax
                if ((p & 1) != 0)                         // IMG:5742 : test si,1
                    p++;

                for (var k = 0; k < nombre; k++, p += 4)
                {
                    var cle = (short)Memory.ReadWord(p);
                    if (cle == v)                         // IMG:575E
                    {
                        p += 2;
                        p += (short)Memory.ReadWord(p) + 2;
                        text = $"op_2E table ({v}) -> entree {k} en {p:X5}";
                        return p;
                    }

                    if (v < cle)                          // IMG:574D — cles triees
                    {
                        p += 4 * (nombre - k);
                        text = $"op_2E table ({v}) : au-dela de la cle {cle}";
                        return p;
                    }
                }

                text = $"op_2E table ({v}) : aucune des {nombre} cles";
                return p;
            }

            // -- branchements : si faux (12/13/14), si vrai (15/16/17),
            //    si dx == cx (18/19/1A), si dx != cx (1B/1C/1D) ---------------
            case >= 0x12 and <= 0x1D:
            {
                var width = (op - 0x12) % 3 + 1;          // 1, 2 ou 3 octets
                int d = width == 1 ? Memory.ReadSByte(p) : (short)Memory.ReadWord(p);
                p += width;
                var taken = ((op - 0x12) / 3) switch
                {
                    0 => Dx == 0,
                    1 => Dx != 0,
                    2 => Dx == Cx,
                    _ => Dx != Cx,
                };
                text = taken ? $"branche {p + d:X5} (dx={Dx})" : $"branche non prise (dx={Dx})";
                return taken ? p + d : p;
            }

            // -- decremente et boucle (IMG:2837/2850/286A) --------------------
            // « djnz » : deplacement d'abord, puis une destination sur la table
            // += ; dx = -1 ; si le resultat de l'addition n'est pas nul, saut
            // relatif depuis l'octet de deplacement.
            case 0x2B or 0x2C or 0x2D:
            {
                var dispPos = p;
                var width = op == 0x2B ? 1 : 2;
                p += width + (op == 0x2D ? 1 : 0);
                Dx = -1;
                var dDj = ReadDestination(ref p, add: true);
                if (_lastStored != 0)
                {
                    int disp = op == 0x2B ? Memory.ReadSByte(dispPos) : (short)Memory.ReadWord(dispPos);
                    var target = dispPos + width + (op == 0x2D ? 1 : 0) + disp;
                    text = $"op_{op:X2} boucle ({_lastStored} restant) -> {target:X5} {dDj}";
                    return target;
                }

                text = $"op_{op:X2} boucle finie {dDj}";
                return p;
            }

            // -- fin de tache (IMG:57B0) : endormir puis ceder ----------------
            // -- envoyer un message a une tache (IMG:57D9) --------------------
            // `op_61 <n> <cible> <arg…>` : n+1 opérandes sont poussés dans
            // l'anneau de messages de la tâche visée, puis le bit 7 de son
            // `bp-0x24` arme son gestionnaire « avant ». C'est la chorégraphie
            // de l'introduction : une scène en appelle une autre par ce canal.
            // Le mode `72` dépile un message, `op_66` vide l'anneau.
            case 0x61:
            {
                var n61 = Memory.ReadByte(p++) + 1;       // IMG:57DB
                var cible = Evaluate(ref p);
                var tctx = cible == -1 ? 0
                    : Memory.ReadWord(Layout.ObjectTableOffset + (cible & 0xFFFF));

                // IMG:57F7 — bit 0 mis : la cible refuse les messages.
                if (tctx == 0 || (Memory.ReadByte(tctx - 0x24) & 1) != 0)
                {
                    for (var k = 0; k < n61; k++)         // IMG:584C — on consomme
                        Evaluate(ref p);
                    text = $"op_61 message a {cible} : refuse ({n61} argument(s))";
                    return p;
                }

                var poses = PostMessage(tctx, n61, ref p);
                text = $"op_61 message a {cible} : {poses}/{n61} argument(s)";
                return p;
            }

            // IMG:588A — le gestionnaire a fini : la tête de lecture rejoint la
            // tête d'écriture et le bit 7 retombe. IMG:5898 y ajoute le bit 0.
            case 0x63 or 0x66:
            {
                if (op == 0x63)
                    Memory.WriteByte(Context - 0x24,
                        (byte)(Memory.ReadByte(Context - 0x24) | 1));
                Memory.WriteWord(Context - 0x1E, Memory.ReadWord(Context - 0x1C));
                Memory.WriteByte(Context - 0x24,
                    (byte)(Memory.ReadByte(Context - 0x24) & 0x7F));
                text = op == 0x63 ? "op_63 ferme la boite aux lettres" : "op_66 boite videe";
                return p;
            }

            // IMG:58A1 / 58A7 / 58AD — les deux autres bits de bp-0x24 : 0 clôt
            // la boîte aux lettres, 1 suspend le gestionnaire « avant ».
            case 0x62 or 0x64 or 0x65:
            {
                var masque = op switch { 0x62 => ~1, 0x64 => ~2, _ => 2 };
                var avant = Memory.ReadByte(Context - 0x24);
                Memory.WriteByte(Context - 0x24,
                    (byte)(op == 0x65 ? avant | masque : avant & masque));
                text = $"op_{op:X2} drapeaux de tache -> {Memory.ReadByte(Context - 0x24):X2}";
                return p;
            }

            // -- la cadence du jeu (IMG:58B3) ---------------------------------
            // `ss:[0C99]` est le nombre d'interruptions d'horloge que dure un
            // tic. La barriere de fin de tic (IMG:3D60) attend tant que
            // `ss:[0C99] > ss:[0C9A]`, puis remet le compteur a zero ; c'est le
            // gestionnaire d'INT 08h (IMG:0DAC) qui incremente ce dernier.
            // L'horloge est calibree au demarrage (IMG:0C50) : le programme
            // mesure une trame video en tops de PIT en guettant le retour de
            // balayage (port 0x3DA, bit 3), en prend la moitie, et reprogramme
            // le canal 0 la-dessus — soit deux interruptions par trame, environ
            // 140 Hz sur les 70 Hz du mode 13h.
            case 0x6A:
            {
                TickDivider = (byte)Evaluate(ref p);
                text = $"op_6A cadence : {TickDivider} top(s) d'horloge par tic"
                       + (TickDivider == 0 ? " (sans attente)"
                           : $" — {TimerHz / (double)TickDivider:F1} tics/s");
                return p;
            }

            // -- endormir / reveiller UNE AUTRE tache (IMG:5798 / IMG:57C1) ---
            // L'operande est une poignee de tache — l'entree de la table
            // d'objets, celle que rend op_40. Le drapeau d'eveil de cette tache
            // (`es:[di-4]`) passe a 0 ou a 1. C'est le rendez-vous de toute
            // l'introduction : une scene s'endort a la fin de son travail
            // (op_3F) et la suivante la relance. Les franchir sans rien faire
            // laissait la presentation endormie pour toujours.
            case 0x35 or 0x3E:
            {
                var poignee = Evaluate(ref p);
                var quoi = op == 0x3E ? "reveille" : "endort";
                if (poignee >= 0)
                {
                    var ctx = Memory.ReadWord(Layout.ObjectTableOffset + poignee);
                    if (ctx != 0)
                        Memory.WriteByte(ctx - 4, (byte)(op == 0x3E ? 1 : 0));
                    else
                        quoi += " (tache absente)";
                }

                text = $"op_{op:X2} {quoi} la tache {poignee}";
                return p;
            }

            // -- endormir la tache courante (IMG:57B0) ------------------------
            // `mov byte es:[bp-4], 0` puis, si ss:[0C19] n'est pas nul,
            // `jmp 0x2D94` — le meme `add sp,2 / ret` que op_42, donc le meme
            // abandon du tic. L'ordonnanceur (IMG:2632) met ss:[0C19] a zero
            // avant les gestionnaires de tic et l'incremente avant le fil
            // principal (IMG:26AA) : dans un fil principal — tout ce que nous
            // executons — op_3F **cede donc le tic** en plus d'eteindre bp-4.
            // Le lire comme un simple `ret` faisait tourner en rond la boucle
            // « s'endort ; si condition, recommencer » de l'ecran-titre.
            case 0x3F:
                Memory.WriteByte(Context - 4, 0);
                text = "s'endort";
                if (!InMainThread)                        // IMG:57BB : ss:[0C19] nul
                    return p;
                throw new TickYield(p);

            // -- ceder le tic (IMG:2D94 : add sp,2 / ret) ---------------------
            // Sort de la boucle d'interpretation sans toucher bp-4. Le
            // gestionnaire ne range rien : c'est l'ordonnanceur qui sauve le
            // point atteint, et seulement pour le fil principal (IMG:26B2).
            case 0x42:
                text = "cede le tic";
                throw new TickYield(p);

            // -- declarer un tableau (IMG:5713) -------------------------------
            // Ecrit les metadonnees AVANT la variable : nombre de dimensions a
            // [off-1], premier pas (octet) a [off-2], pas suivants (mots) en
            // descendant — la disposition que lit IMG:6C2E (§12).
            case 0x29:
            {
                var off = (short)Memory.ReadWord(p);
                p += 2;
                var dims = Memory.ReadByte(p++);
                Memory.WriteByte(Context + off - 1, dims);
                Memory.WriteByte(Context + off - 2, Memory.ReadByte(p++));
                for (var k = 0; k < dims; k++)
                {
                    Memory.WriteWord(Context + off - 4 - 2 * k, Memory.ReadWord(p));
                    p += 2;
                }

                text = $"op_29 tableau var[{off:X}] dims={dims}";
                return p;
            }

            // -- definir un element affichable (IMG:2DED) ---------------------
            case 0x46:
            {
                var id = (short)Memory.ReadWord(p);
                p += 2;
                var v = _rootContext + id;                // bx = id + ss:[0BF6]
                Memory.WriteByte(v, (byte)(Memory.ReadByte(v) | 0x40));
                Memory.WriteByte(v + 1, Memory.ReadByte(p++));
                for (var k = 0; k < 0x20; k++)            // rep movsb, cx = 0x20
                    Memory.WriteByte(v + 6 + k, Memory.ReadByte(p + k));
                p += 0x20;

                // IMG:2E0A — alloue un noeud d'affichage et le remplit depuis le
                // descripteur. L'insertion triee (IMG:3288/32E4) attendra le rendu.
                var node = _recordFreeHead;
                if (node != 0)
                {
                    _recordFreeHead = Memory.ReadWord(node + 4);
                    Memory.WriteWord(v + 2, (ushort)node);
                    Memory.WriteWord(node + 6, 0);
                    Memory.WriteWord(v + 4, 0);
                    Memory.WriteByte(node + 1, Memory.ReadByte(v + 1));
                    var x = Memory.ReadWord(v + 0x0E);
                    var y = Memory.ReadWord(v + 0x10);
                    Memory.WriteWord(node + 0x0C, (ushort)(x & 0xFFF0));
                    Memory.WriteWord(node + 0x0E, y);
                    Memory.WriteWord(node + 0x10, 0x7FFF);
                    Memory.WriteWord(node + 0x16, (ushort)((x + Memory.ReadWord(v + 0x12)) | 0xF));
                    Memory.WriteWord(node + 0x18, (ushort)(y + Memory.ReadWord(v + 0x14)));
                    Memory.WriteWord(v + 0x2A, 0);
                    Memory.WriteWord(v + 0x2C, 0);
                    Memory.WriteWord(v + 0x2E, 0);
                }

                if (!ElementIds.Contains(id))
                    ElementIds.Add(id);
                text = $"op_46 element var[{id:X}] noeud {node:X5}";
                return p;
            }

            // -- alignement (IMG:369B) ----------------------------------------
            // Le premier opérande n'est pas rangé tel quel : quatre bits sont
            // testés du plus haut au plus bas (`0x10`, `8`, `4`, `2`) et le
            // rang du premier trouvé — 4, 3, 2, 1, sinon 0 — devient `bp-0x2C`.
            // Le second opérande va en `bp-0x2D`, brut.
            case 0xD0:
            {
                var bits = Evaluate(ref p);
                byte rang = (bits & 0x10) != 0 ? (byte)4
                          : (bits & 0x08) != 0 ? (byte)3
                          : (bits & 0x04) != 0 ? (byte)2
                          : (bits & 0x02) != 0 ? (byte)1
                          : (byte)0;
                Memory.WriteByte(Context - 0x2C, rang);
                var second = (byte)Evaluate(ref p);
                Memory.WriteByte(Context - 0x2D, second);
                text = $"op_D0 alignement {rang} ({bits:X}), {second}";
                return p;
            }

            // -- IMG:36D0 : un octet retenu, trois opérandes jetés ------------
            // `bp-0x2F` prend le premier ; les trois appels au décodeur qui
            // suivent (IMG:36D7, 36DA, 36DD) ne rangent rien. Le gabarit compte
            // quatre expressions, l'effet une seule.
            case 0xD6:
            {
                var v = (byte)Evaluate(ref p);
                Memory.WriteByte(Context - 0x2F, v);
                var j1 = Evaluate(ref p);
                var j2 = Evaluate(ref p);
                var j3 = Evaluate(ref p);
                text = $"op_D6 {v} (puis {j1}, {j2}, {j3} — jetés)";
                return p;
            }

            // -- parametres de tache (IMG:3680) : bp-0x26 et bp-0x27 ----------
            case 0xC7:
            {
                Memory.WriteByte(Context - 0x26, (byte)Evaluate(ref p));
                var b = (byte)Evaluate(ref p);
                Memory.WriteByte(Context - 0x27, b);
                text = $"op_C7 ({Memory.ReadByte(Context - 0x26)}, {b})";
                return p;
            }

            // -- defilement (IMG:65E9) : accumule dans ss:[0B98]/[0B9A] -------
            case 0x7F:
            {
                _scrollX += Evaluate(ref p);
                _scrollY += Evaluate(ref p);
                text = $"op_7F defilement ({_scrollX}, {_scrollY})";
                return p;
            }

            // -- `cboxf` (7C, IMG:64D0) : le rectangle plein -------------------
            // Deux écarts, pas deux coins : le rectangle part de la position de
            // tracé courante (`ss:[0B98]`/`ss:[0B9A]`, celle que `cplot` pose)
            // et la fait AVANCER de ces écarts. Un écart négatif recule le coin
            // et se retourne (`IMG:6528`).
            //
            // L'encre est celle de `cink` (`ss:[0B9C]`) ; hors VGA `IMG:6516`
            // n'en garde que deux bits — quatre couleurs. Nous sommes toujours
            // en VGA (`ss:[2896] == 1`), donc l'encre passe entière.
            //
            // La boîte alignée sur seize pixels que `IMG:655B` calcule ensuite
            // (`and 0xFFF0` à gauche, `or 0x0F` à droite) n'est PAS la surface
            // peinte : c'est la région à rafraîchir, que le chemin ordinaire du
            // rendu remplit lui aussi (`IMG:3EFB`), aux bornes exactes du nœud
            // et sans alignement. Notre fenêtre repeint tout l'écran à chaque
            // image ; elle n'en a pas l'usage.
            case 0x7C:
            {
                var largeur = Evaluate(ref p);                // IMG:64D2
                var hauteur = Evaluate(ref p);                // IMG:64D5 — par IMG:699E
                var x = _scrollX;                             // IMG:64EC, AVANT l'avance
                var y = _scrollY;
                var encre = _traceEncre;                      // IMG:6509

                _scrollX += largeur;                          // IMG:651E
                _scrollY += hauteur;

                if (largeur < 0)                              // IMG:6528
                {
                    x += largeur;
                    largeur = (short)-largeur;
                }

                if (hauteur < 0)                              // IMG:6532
                {
                    y += hauteur;
                    hauteur = (short)-hauteur;
                }

                // Le descripteur porte les dimensions MOINS UN (en-tête de
                // lutin de type 0x01) ; on range ici celles du tracé.
                RectanglesPoses.Add((x, y, (short)(largeur + 1), (short)(hauteur + 1), encre));
                text = $"op_7C rectangle ({x}, {y}) {largeur + 1}x{hauteur + 1}"
                       + $" encre {encre} -> curseur ({_scrollX}, {_scrollY})";
                return p;
            }

            // -- `cdefcolor` (69, IMG:5B6C) -----------------------------------
            // Deux expressions — le rang, puis la couleur, celle-ci par
            // `IMG:699E`, l'entrée du décodeur qui range dans `cx` sans perdre
            // `dx`. Puis un MOT, octets retournés (`xchg cl,ch`), à
            // `ss:[0E43] + 2 × rang`, et la palette repart au matériel
            // (`IMG:5B87` appelle `IMG:5B4A`).
            //
            // La garde est `ss:[0x2897] == 1`. Ce drapeau se pose en
            // `IMG:1571F` pour tout mode vidéo autre que 0, 1 et 3 — donc, en
            // VGA (`cs:[0x3A6] = 5`, §B), il vaut UN et l'opcode agit.
            //
            // **Réserve.** Le pas de deux octets ne s'accorde pas avec les
            // trois octets par couleur d'une palette VGA. Ou bien `ss:[0E43]`
            // porte, dans ce chemin, une palette de MOTS que le pilote
            // (`lcall 0E97:0014`) convertit, ou bien l'opcode abîme la palette
            // en VGA — un défaut de plus du genre §AB. Aucun script mesuré ne
            // le franchit : on écrit ce que le binaire écrit, et on le dit.
            case 0x69:
            {
                var rang = (ushort)Evaluate(ref p);
                var couleur = (ushort)Evaluate(ref p);        // IMG:699E
                _palette ??= new byte[768];

                var a = 2 * rang;
                var pose = a + 1 < _palette.Length;
                if (pose)
                {
                    _palette[a] = (byte)(couleur >> 8);       // `xchg cl,ch` puis mot
                    _palette[a + 1] = (byte)couleur;
                    PaletteSale = true;                       // IMG:5B87
                }

                text = $"op_69 couleur {rang} := {couleur:X4}"
                       + (pose ? "" : " (hors palette)");
                return p;
            }

            // -- `capproach` (8C) et `cescape` (8D) — IMG:68B6 / IMG:692A -----
            // Ils choisissent une DIRECTION, ils ne déplacent rien. Parmi les
            // vecteurs disponibles, celui dont le produit scalaire avec la
            // direction de la cible est le plus grand (`capproach`) ou le plus
            // petit (`cescape`) devient le vecteur propre de la tâche
            // (`bp+9/0A/0B`), et son rang va dans `bp+8`.
            //
            // Les vecteurs viennent du jeu de la tâche (`bp-0x20`, posé par
            // `csetvect`) ou, s'il n'y en a pas, d'une table de VINGT-SIX
            // gravée dans le code en `cs:0x6866` (IMG:680A) : le cube 3×3×3
            // moins son centre, les huit du plan d'abord, puis ceux qui
            // montent, puis ceux qui descendent.
            case 0x8C or 0x8D:
            {
                var cible = Evaluate(ref p);
                if (cible == -1)                              // IMG:68B9 / IMG:6930
                {
                    text = $"op_{op:X2} cible -1 — rien";
                    return p;
                }

                // IMG:67C1 — l'écart vers la cible, dans ss:[0C6A/6C/6E].
                var visee = Memory.ReadWord(Layout.ObjectTableOffset + (ushort)cible);
                var ex = (short)(Memory.ReadWord(visee) - Memory.ReadWord(Context));
                var ey = (short)(Memory.ReadWord(visee + 2) - Memory.ReadWord(Context + 2));
                var ez = (short)(Memory.ReadWord(visee + 4) - Memory.ReadWord(Context + 4));

                // IMG:67F0 — le jeu de la tâche, ou celui du moteur.
                var jeu = (short)Memory.ReadWord(Context - 0x20);
                var tete = jeu != 0
                    ? Memory.ReadFarPointer(Context + FieldScriptBlock) + jeu
                    : -1;

                var combien = (jeu != 0 ? Memory.ReadByte(tete) : (byte)VecteursGraves[0]) + 1;

                sbyte Composante(int rang, int axe) => jeu != 0
                    ? Memory.ReadSByte(tete + 1 + 3 * rang + axe)
                    : VecteursGraves[1 + 3 * rang + axe];

                var meilleur = -1;
                var score = op == 0x8C ? int.MinValue : int.MaxValue;
                for (var k = 0; k < combien; k++)
                {
                    // IMG:6813 — le produit scalaire, sur 32 bits signés.
                    var d = Composante(k, 0) * ex + Composante(k, 1) * ey + Composante(k, 2) * ez;
                    if (op == 0x8C ? d > score : d < score)   // IMG:68DD / IMG:6951
                    {
                        score = d;
                        meilleur = k;
                    }
                }

                if (meilleur >= 0)
                {
                    Memory.WriteByte(Context + 8, (byte)meilleur);    // IMG:690A
                    for (var axe = 0; axe < 3; axe++)                 // IMG:6913
                        Memory.WriteByte(Context + 9 + axe, (byte)Composante(meilleur, axe));
                }

                var r = Math.Max(meilleur, 0);
                text = $"op_{op:X2} {(op == 0x8C ? "approche" : "fuite")} de {cible:X}"
                       + $" ({ex},{ey},{ez}) -> vecteur {meilleur}/{combien}"
                       + $" ({Composante(r, 0)},{Composante(r, 1)},{Composante(r, 2)})";
                return p;
            }

            // -- les huit recherches par distance -----------------------------
            // `cnear*` et `cview*` sont le MEME code : `IMG:5353` (cneartyp) et
            // `IMG:5594` (cviewtyp) tombent tous deux dans `IMG:536C`, et de
            // même pour la matière (`IMG:5292`) et la classe (`IMG:5454`). Le
            // drapeau `ss:[0C76]` seul les sépare : à zéro, la sphère ; à un,
            // le cône, dont un opérande de plus donne l'ouverture.
            //
            //   59 cnearent  portée, entrée                  une seule entité
            //   5C cviewent  portée, cône, entrée            idem
            //   5B cnearmat  portée, masque                  filtre IMG:4FD0
            //   5E cviewmat  portée, cône, masque            idem
            //   5A cneartyp  portée + mot direct             filtre es:[di-0x10]
            //   5D cviewtyp  portée, cône + mot direct       idem
            //   CB cnearcla  portée + mot direct             filtre es:[di+0x0C]
            //   CC cviewcla  portée, cône + mot direct       idem
            case 0x59 or 0x5A or 0x5B or 0x5C or 0x5D or 0x5E or 0xCB or 0xCC:
            {
                _modeVue = op is 0x5C or 0x5D or 0x5E or 0xCC;   // ss:[0C76]
                var portee = (ushort)Evaluate(ref p);
                _portee2 = (uint)portee * portee;                // `mul dx` : NON signé
                if (_modeVue)
                    _cone = (ushort)Evaluate(ref p);             // ss:[0C7C]

                string quoi;
                int combien;
                switch (op)
                {
                    case 0x59 or 0x5C:                           // IMG:5533 — une entité donnée
                    {
                        var cible = (ushort)Evaluate(ref p);
                        _queryResults.Clear();
                        var ctx = Memory.ReadWord(Layout.ObjectTableOffset + cible);
                        // IMG:5541 ne teste que le lieu : pas d'exclusion de soi.
                        combien = ctx != 0
                                  && Memory.ReadWord(ctx + 6) == Memory.ReadWord(Context + 6)
                                  && DansLaPortee(ctx, out _)
                            ? 1 : 0;
                        if (combien == 1)
                            _queryResults.Add(cible);
                        CloreRequete();
                        quoi = $"entite {cible:X}";
                        break;
                    }

                    case 0x5B or 0x5E:                           // IMG:5292 — la matière
                        // IMG:528D / IMG:558C : un OCTET, comme `cfindmat`.
                        _masqueContact = (ushort)((_masqueContact & 0xFF00)
                                                  | (byte)Evaluate(ref p));
                        // IMG:52D0..52DA ne compare pas `bp` à `di` : une entité
                        // peut se trouver elle-même si sa propre matière colle.
                        combien = RechercheParDistance(PorteLaMatiere, false);
                        quoi = $"matiere {_masqueContact:X4}";
                        break;

                    case 0x5A or 0x5D:                           // IMG:536C — la ressource
                    {
                        var res = Memory.ReadWord(p);            // IMG:5369 — mot DIRECT
                        p += 2;
                        combien = RechercheParDistance(
                            c => Memory.ReadWord(c - 0x10) == res, true);
                        quoi = $"ressource {res:X}";
                        break;
                    }

                    default:                                     // CB/CC — IMG:5454, la classe
                    {
                        var classe = (byte)Memory.ReadWord(p);   // IMG:5451 — mot DIRECT, octet comparé
                        p += 2;
                        combien = RechercheParDistance(
                            c => Memory.ReadByte(c + 0x0C) == classe, true);
                        quoi = $"classe {classe}";
                        break;
                    }
                }

                var dPr = ReadDestination(ref p);
                text = $"op_{op:X2} {(_modeVue ? "vue" : "proximite")}({quoi},"
                       + $" portee={portee}{(_modeVue ? $", cone={_cone}" : "")})"
                       + $" -> {combien} entite(s), {Dx} {dPr}";
                return p;
            }


            // -- souris (IMG:6649 -> IMG:1259) --------------------------------
            // Trois mots tenus par le gestionnaire de la souris
            // (cs:[11BD/11BF/11C1]) et rangés par **trois** octets de
            // destination : abscisse, ordonnée, boutons. La consommation
            // générée disait « aucun opérande » — l'opcode était franchi sans
            // rien lire, et tout ce qui suivait glissait.
            case 0x86:
            {
                // IMG:01293 — sans pilote de souris (`ss:[0CA3]` non nul), la
                // lecture rend (-1, -1, 0). Le script s'en sert pour savoir
                // qu'il n'y en a pas ; rendre (0,0,0) le ferait croire à un
                // curseur posé en haut à gauche.
                //
                // IMG:0127B/01284 — deux ajustements que le mode VGA n'active
                // pas : la division par deux de l'abscisse ne vaut que si
                // `ss:[2896] != 1`, et l'ajout de 1 que si `ss:[2896] == 0`.
                // IMG:15715 met ce drapeau à 1 pour tout mode au delà de 3,
                // donc pour le nôtre. Les coordonnées passent telles quelles.
                var (mx, my, mb) = SourisPresente
                    ? (MouseX, MouseY, ConsommerBoutons())
                    : ((short)-1, (short)-1, (short)0);

                Dx = mx;
                var dx86 = ReadDestination(ref p);
                Dx = my;
                var dy86 = ReadDestination(ref p);
                Dx = mb;
                var db86 = ReadDestination(ref p);
                text = $"op_86 souris ({mx}, {my}, {mb}) {dx86} {dy86} {db86}";
                if (_espionTaches)
                    System.Console.Error.WriteLine(
                        $"SOURIS tic {Tick} : op_86 lu par ctx {Context:X5} ({mx},{my},{mb})");
                return p;
            }

            // -- toutes les taches d'un identifiant (IMG:510F) -----------------
            // Le frère de op_5A, sans le critère de distance : il parcourt la
            // table d'objets et retient chaque tâche dont l'identifiant
            // (contexte-0x10) vaut le mot lu, la tâche courante exceptée. Le
            // résultat va dans la même table ss:[1E7E], et op_57 en donne la
            // suite. La consommation générée disait « 3 octets directs » : c'est
            // un mot **et** un octet de destination (IMG:4BDA : jmp 291B).
            case 0x94:
            {
                var wanted = Memory.ReadWord(p);
                p += 2;

                _queryResults.Clear();
                    var table = Layout.ObjectTableOffset;
                var e94 = 0;
                while (true)
                {
                    var ctx = Memory.ReadWord(table + e94);
                    if (ctx != 0 && ctx != Context && Memory.ReadWord(ctx - 0x10) == wanted)
                    {
                        AjouterResultat((ushort)e94);
                        // IMG:5146 — le drapeau ss:[0C96] decide si la boucle
                        // continue. A zero, la recherche s'arrete au premier.
                        if (!_queryAll)
                            break;
                    }

                    e94 = Memory.ReadWord(table + e94 + 4);
                    if (e94 == 0)
                        break;
                }

                CloreRequete();
                var d94 = ReadDestination(ref p);
                text = $"op_94 taches d'identifiant {wanted:X} -> {Dx} {d94}";
                return p;
            }

            // -- position absolue de la tache (IMG:3B86) ----------------------
            // Les trois premiers mots du contexte sont x, y, z — ceux-la memes
            // que `cneartyp` soustrait pour sa distance. `cset` les pose,
            // `cmov` (IMG:3B9C) les ajoute.
            case 0x4C or 0x4D:
            {
                var dep = op == 0x4D;

                // Le gestionnaire ALTERNE evaluation et rangement :
                // `call 69A6 / mov es:[bp],dx / call 69A6 / mov es:[bp+2],dx`.
                // Tout evaluer d'abord ferait lire a la deuxieme expression un
                // x qui n'a pas encore change.
                short Poser(int champ, short v)
                {
                    var n = dep ? (short)(Memory.ReadWord(Context + champ) + v) : v;
                    Memory.WriteWord(Context + champ, (ushort)n);
                    return v;
                }

                var v0 = Poser(0, Evaluate(ref p));
                var v1 = Poser(2, Evaluate(ref p));
                var v2 = Poser(4, Evaluate(ref p));
                text = $"op_{op:X2} {(dep ? "deplace" : "position")} ({v0}, {v1}, {v2})";
                return p;
            }

            // -- forme de la tache (IMG:48B5 / IMG:48BD) ----------------------
            // Un seul mot, en `bp-0x1A`. `cdelforme` y met -1, ce qui vaut
            // « aucune » : le gestionnaire n'a pas d'autre corps.
            case 0x51 or 0x52:
            {
                short forme = -1;
                if (op == 0x51)
                    forme = Evaluate(ref p);
                Memory.WriteWord(Context - 0x1A, (ushort)forme);
                text = $"op_{op:X2} forme {forme}";
                return p;
            }

            // -- chainage de la tache (IMG:3678) ------------------------------
            case 0x83:
            {
                var lien = Evaluate(ref p);
                Memory.WriteWord(Context - 0x2A, (ushort)lien);
                text = $"op_83 chainage {lien}";
                return p;
            }

            // -- ordre d'affichage du sprite (IMG:36C8) -----------------------
            case 0xCF:
            {
                var ordre = (byte)Evaluate(ref p);
                Memory.WriteByte(Context - 0x2B, ordre);
                text = $"op_CF ordre {ordre}";
                return p;
            }

            // -- reduction (IMG:368F / IMG:3695) ------------------------------
            // Deux opcodes sans operande, qui n'ecrivent qu'un octet : zero pour
            // `credon`, 0xFF pour `credoff`.
            case 0x9F or 0xA0:
            {
                Memory.WriteByte(Context - 0x25, op == 0xA0 ? (byte)0xFF : (byte)0);
                text = op == 0xA0 ? "op_A0 reduction coupee" : "op_9F reduction active";
                return p;
            }

            // -- pointeur de souris (IMG:660D / IMG:662E) ---------------------
            // `ss:[0CA3]` interdit tout quand la souris est absente ; `ss:[0CB1]`
            // porte l'etat du pointeur, et `ss:[0CB2]` demande son redessin. Le
            // dessin lui-meme (IMG:F96A / F8B8 / F9CD) est dans la vue, qui
            // sauve le fond, pose le curseur et le defait a l'image suivante.
            case 0x84 or 0x85:
            {
                if (SourisPresente)
                {
                    var allume = op == 0x84;
                    if (allume != PointeurVisible)
                    {
                        PointeurVisible = allume;
                        PointeurARedessiner = allume;     // ss:[0CB2] = 0xFF
                    }
                }

                text = op == 0x84 ? "op_84 pointeur visible" : "op_85 pointeur cache";
                if (_sacDetaille && op == 0x85 && _sacFenetre < 0)
                {
                    _sacFenetre = Tick + 8;
                    System.Console.Error.WriteLine(
                        $"SACOP === pointeur cache au tic {Tick} ; on dicte la tache "
                        + $"{_derniereTachePose:X5} (la derniere a avoir pose) sur 8 tics ===");
                }

                if (_espionPointeur)
                    System.Console.Error.WriteLine(
                        $"POINTEUR tic {Tick} : {text} (souris presente {SourisPresente}, "
                        + $"visible {PointeurVisible})");
                return p;
            }

            // -- forme du pointeur (IMG:665C) ---------------------------------
            // Le bloc designe devient le dessin du pointeur : `ss:[0C15] = 0`,
            // donc la table du script courant. IMG:0667A resout l'entree en
            // BLOC (IMG:39F5) avant de la ranger — c'est un bloc qu'on garde,
            // pas une entree, et le curseur ne se resout donc qu'une fois.
            case 0x87:
            {
                var bloc87 = Evaluate(ref p);
                PointeurBloc = ResolveBlock(bloc87, racine: false);
                if (_espionPointeur)
                    System.Console.Error.WriteLine(
                        $"POINTEUR tic {Tick} : op_87 forme {bloc87} -> "
                        + (PointeurBloc is { } e87 ? e87.ToString("X5") : "INTROUVABLE"));
                text = $"op_87 pointeur bloc {bloc87}"
                       + (PointeurBloc is { } a87 ? $" -> {a87:X5}" : " (introuvable)");
                return p;
            }

            // -- deux opcodes que le portage PC a vides (IMG:58CE / IMG:67AE) --
            // `clinepalet` — la rupture de palette en cours de balayage — et
            // `cxyscroll` evaluent leurs deux operandes et rendent la main sans
            // rien en faire. Ce ne sont pas des non-operations : le gabarit
            // compte, et il fait deux expressions. Les nommer ici evite de les
            // compter comme des effets perdus.
            case 0x82 or 0xBD or 0xD8:
            {
                var a1 = Evaluate(ref p);
                var a2 = Evaluate(ref p);
                text = $"op_{op:X2} ({a1}, {a2}) — vide dans le portage PC";
                return p;
            }

            // -- recherche par CLASSE (IMG:515F) ------------------------------
            // Le troisième de la famille, après `cfindtyp` (94, sur
            // l'identifiant de ressource) et `clistent` (9C, sans critère) :
            // celui-ci compare un OCTET, `es:[ctx+0x0C]`, à l'opérande. Même
            // boucle, même drapeau `ss:[0C96]`, même queue.
            case 0xCA:
            {
                var classe = (byte)Evaluate(ref p);
                _queryResults.Clear();
                    var tCA = Layout.ObjectTableOffset;
                var eCA = 0;
                while (true)
                {
                    var ctx = Memory.ReadWord(tCA + eCA);
                    if (ctx != 0 && ctx != Context && Memory.ReadByte(ctx + 0x0C) == classe)
                    {
                        AjouterResultat((ushort)eCA);
                        if (!_queryAll)                       // IMG:5196
                            break;
                    }

                    eCA = Memory.ReadWord(tCA + eCA + 4);
                    if (eCA == 0)
                        break;
                }

                CloreRequete();
                var dCA = ReadDestination(ref p);
                text = $"op_CA classe {classe} -> {Dx} {dCA}";
                return p;
            }

            // -- `cfindmat` (93, IMG:50BD) ------------------------------------
            // La matière, sans la géométrie : quelles entités portent une forme
            // dont le masque croise le nôtre. Trois différences avec la famille
            // du contact, toutes trois dans le binaire :
            //
            //   * le masque n'est posé que sur l'OCTET BAS de `ss:[0C74]`
            //     (`IMG:50C0` : `mov byte ptr ss:[0xc74], dl`) — le haut garde
            //     ce que la requête précédente y avait mis ;
            //   * ni le lieu ni la position n'entrent en compte ;
            //   * `IMG:50E5` **lit** la table jumelle au lieu de l'écrire
            //     (`mov ax, ss:[di+0x100]` là où `IMG:4CE6` fait l'inverse).
            //     `ss:[0C7E]` reçoit donc une valeur périmée, et la jumelle
            //     n'est jamais mise à jour. C'est un défaut du binaire, pas une
            //     lecture approximative : les deux instructions sont les mêmes,
            //     source et destination échangées.
            case 0x93:
            {
                _masqueContact = (ushort)((_masqueContact & 0xFF00)
                                          | (byte)Evaluate(ref p));   // IMG:50C0
                _queryResults.Clear();

                var t93 = Layout.ObjectTableOffset;
                var e93 = 0;
                while (true)
                {
                    var ctx = Memory.ReadWord(t93 + e93);
                    if (ctx != 0 && PorteLaMatiere(ctx))
                    {
                        // IMG:50E5/50EA — la lecture à l'envers, reproduite.
                        _valeurContact = (ushort)ValeurJumelle(_queryResults.Count);
                        _queryResults.Add((ushort)e93);   // IMG:50EE, sans la jumelle
                        if (!_queryAll)                   // IMG:50F6
                            break;
                    }

                    e93 = Memory.ReadWord(t93 + e93 + 4);
                    if (e93 == 0)
                        break;
                }

                CloreRequete();                           // IMG:5105 éteint ss:[0C96]
                var d93 = ReadDestination(ref p);
                text = $"op_93 matiere {_masqueContact:X4} -> {_queryResults.Count - 1}"
                       + $" entite(s), {Dx} {d93}";
                return p;
            }

            // -- les neuf tests de contact (IMG:4BDD) -------------------------
            // Ils ne diffèrent que par la position VISÉE et par l'origine de la
            // forme. Le masque `ss:[0C74]` est toujours l'avant-dernier
            // opérande, la forme `ss:[0C72]` le dernier quand il y en a un.
            //
            //   53 ctstmov   dx,dy,dz + masque            forme propre
            //   54 ctstset   x,y,z    + masque            forme propre
            //   55 cftstmov  dx,dy,dz + masque + forme
            //   56 cftstset  x,y,z    + masque + forme
            //   8E cvtstmov  vecteur propre + masque      forme propre
            //   8F cvftstmov vecteur propre + masque + forme
            //   A3 cwtstmov  centre d'une forme + masque  forme propre
            //   A4 cwftstmov centre d'une forme + masque + forme
            //   A5 ctstform  position propre + masque + forme
            case 0x53 or 0x54 or 0x55 or 0x56 or 0x8E or 0x8F or 0xA3 or 0xA4 or 0xA5:
            {
                var miroir = Memory.ReadByte(Context - 3);        // ss:[0C70]
                short X() => (short)Memory.ReadWord(Context);
                short Y() => (short)Memory.ReadWord(Context + 2);
                short Z() => (short)Memory.ReadWord(Context + 4);
                short px, py, pz;

                switch (op)
                {
                    case 0x53 or 0x55:                            // IMG:4A15 / 4B17
                        px = (short)(Evaluate(ref p) + X());
                        py = (short)(Evaluate(ref p) + Y());
                        pz = (short)(Evaluate(ref p) + Z());
                        break;

                    case 0x54 or 0x56:                            // IMG:4AE1 / 4B59
                        px = Evaluate(ref p);
                        py = Evaluate(ref p);
                        pz = Evaluate(ref p);
                        break;

                    case 0x8E or 0x8F:                            // IMG:4A57 / 4A9C
                        px = (short)(Memory.ReadSByte(Context + 9) + X());
                        py = (short)(Memory.ReadSByte(Context + 0x0A) + Y());
                        pz = (short)(Memory.ReadSByte(Context + 0x0B) + Z());
                        break;

                    case 0xA3 or 0xA4:                            // IMG:4967 / 49A2
                    {
                        var (vx, vy, vz) = VecteurForme(ref p);   // IMG:48CC
                        px = (short)(vx + X());
                        py = (short)(vy + Y());
                        pz = (short)(vz + Z());
                        break;
                    }

                    default:                                      // A5 — IMG:49DD
                        px = X();
                        py = Y();
                        pz = Z();
                        break;
                }

                _masqueContact = (ushort)Evaluate(ref p);         // ss:[0C74], un MOT
                var forme = op is 0x55 or 0x56 or 0x8F or 0xA4 or 0xA5
                    ? Evaluate(ref p)                             // ss:[0C72]
                    : Memory.ReadShort(Context - 0x1A);           // ...ou la sienne

                RechercherContact(px, py, pz, miroir, forme);
                var dCt = ReadDestination(ref p);
                text = $"op_{op:X2} contact ({px},{py},{pz}) forme {forme} masque {_masqueContact:X4}"
                       + $" -> chaine {_chaineContact}, formes {_formesContact},"
                       + $" candidats {_candidatsContact}, {_queryResults.Count - 1} touche(s),"
                       + $" {Dx} {dCt}";
                return p;
            }

            // -- déplacement le long du vecteur propre (IMG:3BB2) -------------
            // Les trois octets SIGNÉS `bp+9`, `bp+0x0A`, `bp+0x0B` s'ajoutent à
            // x, y, z. Aucun opérande : la tâche porte son pas avec elle.
            case 0x90:
            {
                for (var k = 0; k < 3; k++)
                    Memory.WriteWord(Context + 2 * k,
                        (ushort)(Memory.ReadWord(Context + 2 * k)
                                 + Memory.ReadSByte(Context + 9 + k)));
                text = "op_90 deplacement du vecteur propre";
                return p;
            }

            // -- déplacement le long du vecteur d'une FORME (IMG:3BCE) --------
            // `cvmov` (90) prend les trois octets que la tâche porte ;
            // `cwmov` (A2) prend le centre de la boîte d'une forme, lu par
            // IMG:48CC — un opérande, aucune destination.
            case 0xA2:
            {
                var (mx, my, mz) = VecteurForme(ref p);
                Memory.WriteWord(Context, (ushort)(Memory.ReadWord(Context) + mx));
                Memory.WriteWord(Context + 2, (ushort)(Memory.ReadWord(Context + 2) + my));
                Memory.WriteWord(Context + 4, (ushort)(Memory.ReadWord(Context + 4) + mz));
                text = $"op_A2 deplacement du vecteur de forme ({mx},{my},{mz})";
                return p;
            }

            // -- deux de plus que le portage PC a vidés -----------------------
            // `cautomode` (D9, IMG:6DA6) évalue une expression, `cautofile`
            // (DA, IMG:6DAA) une CHAÎNE — `IMG:69B8` est l'entrée chaîne du
            // décodeur, pas l'entrée ordinaire — et tous deux rendent la main.
            // Même réserve que pour `cspicprint` : l'échange des deux
            // accumulateurs de chaîne n'est pas modélisé.
            case 0xD9 or 0xDA:
            {
                var vAuto = Evaluate(ref p);
                var quoi = op == 0xDA ? $"« {LastString} »" : vAuto.ToString();
                text = $"op_{op:X2} {quoi} — vide dans le portage PC";
                return p;
            }

            // -- position d'entité RELATIVE à son élément (IMG:2EC0) ----------
            // `op_38` écrit les trois mots `+0x2A/+0x2C/+0x2E` de l'élément tels
            // quels ; `cscset` y met la valeur MOINS la position de l'élément
            // (`+0x16/+0x18/+0x1A`). Même destination, cadre différent.
            //
            // L'ordre compte : la première expression finit en `+0x2A`, la
            // dernière en `+0x2E` — le gestionnaire empile les deux premières
            // et les dépile après avoir traité la troisième.
            case 0x39:
            {
                var e1 = Evaluate(ref p);
                var e2 = Evaluate(ref p);
                var e3 = Evaluate(ref p);
                var v39 = _rootContext + (short)Memory.ReadWord(Context - 0x16);
                Memory.WriteWord(v39 + 0x2E, (ushort)(e3 - (short)Memory.ReadWord(v39 + 0x1A)));
                Memory.WriteWord(v39 + 0x2C, (ushort)(e2 - (short)Memory.ReadWord(v39 + 0x18)));
                Memory.WriteWord(v39 + 0x2A, (ushort)(e1 - (short)Memory.ReadWord(v39 + 0x16)));
                Memory.WriteByte(v39, (byte)(Memory.ReadByte(v39) | 0x80));
                text = $"op_39 element relatif ({e1}, {e2}, {e3})";
                return p;
            }

            // -- effacer TOUS les enregistrements de l'élément (IMG:3AAE) -----
            // Le frère de `cerasen` (4B), sans le critère de priorité :
            // `IMG:3AB4` cherche par élément seul. `ccancel` (DB) est le même,
            // précédé de `ss:[0BF3] = 1`.
            //
            // Le drapeau ne fait PAS sauter la suppression — première lecture,
            // fausse. `IMG:3B00 : jne 0x3B22` mène au retrait **immédiat** :
            // 3B22 décroche l'enregistrement de la chaîne et le rend à la liste
            // libre `ss:[0BEC]`. Sans le drapeau, `IMG:3B08` le MARQUE d'abord
            // (état 1) et ne le libère qu'à la passe de mise à jour. Les deux
            // retirent donc ; seul le moment de la libération les sépare.
            //
            // Comme pour `cerasen`/`ccancen`, les deux temps sont fondus ici :
            // l'enregistrement quitte la chaîne et retourne à la liste libre
            // tout de suite. Il disparaît une image plus tôt qu'à l'origine.
            case 0x4A or 0xDB:
            {
                var el4A = (short)Memory.ReadWord(Context - 0x16);
                var n4A = ViderElement(el4A);
                if (_espionEnr)
                    System.Console.Error.WriteLine(
                        $"ENR tic {Tick} : op_{op:X2} efface element {el4A:X} -> {n4A} "
                        + $"(contexte {Context:X5})");
                text = $"op_{op:X2} efface {n4A} enregistrement(s) de l'element {el4A:X}"
                       + (op == 0xDB ? " (liberation immediate)" : "");
                return p;
            }

            // -- l'horloge, que le portage PC n'a pas branchée ----------------
            // `csettime` (IMG:2CA5) évalue trois expressions puis appelle
            // `IMG:144F` ; `cgettime` (IMG:2CBC) appelle `IMG:1450` puis écrit
            // TROIS destinations. Or `IMG:144E`, `144F` et `1450` sont trois
            // `C3` consécutifs : des `ret` nus. Les deux opcodes ne font que
            // consommer leur flux — mais `cgettime` en consomme trois octets de
            // destination que la table générée ne comptait pas.
            case 0xAE:
            {
                var h = Evaluate(ref p);
                var m = Evaluate(ref p);
                var sec = Evaluate(ref p);
                text = $"op_AE horloge ({h}, {m}, {sec}) — vide dans le portage PC";
                return p;
            }
            case 0xAF:
            {
                Dx = 0;
                var d1AF = ReadDestination(ref p);
                Dx = 0;
                var d2AF = ReadDestination(ref p);
                Dx = 0;
                var d3AF = ReadDestination(ref p);
                text = $"op_AF horloge {d1AF} {d2AF} {d3AF} — vide dans le portage PC";
                return p;
            }

            // -- cstopret (IMG:2D98) ------------------------------------------
            // Les deux chemins finissent par `add sp, 2 / ret` : ils défont le
            // cadre d'appel de l'interprète lui-même et **rendent la main**,
            // exactement comme `cstop`. Ce n'est donc pas une fin de tâche —
            // `IMG:2D94` n'est que ces deux instructions-là.
            //
            // Ce qui les sépare : dans le fil principal (`ss:[0C19]` non nul),
            // le gestionnaire appelle d'abord `IMG:2808`, le corps de `cret`,
            // et dépile donc l'adresse de retour. Hors de lui, il rend la main
            // sans rien dépiler. Un « retourne ET cède », ou juste « cède ».
            case 0x43:
            {
                if (!InMainThread)
                {
                    text = "op_43 cede le tic (hors du fil principal)";
                    throw new TickYield(p);
                }

                var retour = PopPc();
                text = $"op_43 retour {retour:X5} puis cede le tic";
                throw new TickYield(retour);
            }

            // -- lecture et écriture d'un MOT dans le fichier (IMG:63C5/63DE) --
            // Encore le boutisme : `xchg dl, dh` des deux côtés. Les `.FIC`
            // sont des données 68000, et le portage PC les retourne à chaque
            // passage — comme `cfreadb` le fait pour les tableaux (§AA).
            //
            // `cfreadv` se termine par `jmp 0x291b`, un octet de DESTINATION
            // que la table générée ne comptait pas.
            case 0x74:
            {
                short mot = 0;
                if (_fichier is { } f74)
                {
                    var t = new byte[2];
                    if (f74.Read(t, 0, 2) == 2)
                        mot = (short)((t[0] << 8) | t[1]);     // IMG:063D9
                }

                Dx = mot;
                var d74 = ReadDestination(ref p);
                text = $"op_74 lit le mot {mot} {d74}";
                return p;
            }
            case 0x75:
            {
                var v75 = Evaluate(ref p);
                if (_fichier is { } f75)
                {
                    f75.WriteByte((byte)(v75 >> 8));           // IMG:063E6
                    f75.WriteByte((byte)v75);
                }

                text = $"op_75 ecrit le mot {v75}";
                return p;
            }

            // -- tracer un pixel (IMG:649A) -----------------------------------
            // Deux expressions, puis `INT 10h AH=0Ch` : la couleur est l'encre
            // `ss:[0B9C]`, et le mode 3 y met le bit 7 — le OU exclusif du
            // BIOS. `cpset` (7E) pose les mêmes coordonnées sans rien tracer.
            case 0x79 or 0x7E:
            {
                _scrollX = Evaluate(ref p);                    // ss:[0B98]
                var sauve79 = Dx;
                _scrollY = Evaluate(ref p);                    // ss:[0B9A]
                Dx = sauve79;
                if (op == 0x79)
                {
                    PixelsPoses.Add((_scrollX, _scrollY, _traceEncre, _traceMode == 3));
                    text = $"op_79 pixel ({_scrollX}, {_scrollY}) encre {_traceEncre}"
                           + (_traceMode == 3 ? " (ou exclusif)" : "");
                }
                else
                {
                    text = $"op_7E position ({_scrollX}, {_scrollY})";
                }

                return p;
            }

            // -- IMG:6603 : une expression, rien d'autre ----------------------
            case 0x81:
            {
                var v81 = Evaluate(ref p);
                text = $"op_81 ({v81}) — vide dans le portage PC";
                return p;
            }

            // -- la console de texte (IMG:29B5..2AFB) -------------------------
            // Une console DOS, pas l'écran du jeu : `clocate` et `ctab` posent
            // le curseur par `INT 10h AH=2`, et l'impression passe par le BIOS.
            // Ishar tourne en mode graphique du début à la fin, si bien que
            // rien de tout cela ne se voit — mais les GABARITS comptent, et
            // deux d'entre eux étaient faux dans la table générée.
            //
            // `ss:[0BAC]` choisit la présentation : 0 ordinaire, 1 « picture »,
            // 2 « put ». Les trois familles d'opcodes ne diffèrent que par lui.
            case 0x24 or 0x26 or 0xB6 or 0xB7 or 0xB8:
            {
                _consoleMode = op switch { 0xB6 or 0xB7 => (byte)1, 0xB8 => (byte)2, _ => (byte)0 };

                // op_B7 passe par IMG:69B5, l'entrée CHAÎNE du décodeur ; les
                // autres par IMG:69A6, l'entrée ordinaire. Les deux décodent
                // les mêmes octets — le gabarit est donc identique — mais
                // IMG:69B8 ÉCHANGE d'abord les deux accumulateurs de chaîne,
                // `ss:[0C58]` et `ss:[0C5A]`. Nous n'en avons qu'un
                // (`LastString`) : le double tampon n'est pas modélisé, et ce
                // qu'imprime `cspicprint` peut donc venir du mauvais des deux.
                // Aucun script franchi ne l'emploie ; la remarque vaut pour le
                // jour où l'un le fera.
                var v = Evaluate(ref p);
                var sortie = op is 0x26 or 0xB7 ? LastString : v.ToString();

                // Le mode 2 est celui de l'ECRAN, pas de la console.
                //
                // Les six opcodes vont par paires — nombre et chaine — et ne
                // different que par `ss:[0BAC]` : 0 la console, 1 « picture »,
                // 2 « put ». `op_B9` (chaine, mode 2) passait deja par le
                // moteur de texte en lutins ; son jumeau `op_B8` (NOMBRE, mode
                // 2) tombait ici, dans une console que rien n'affiche.
                //
                // Ce sont exactement les valeurs de la fiche de personnage :
                // niveau, experience, vitalite, physique, psychique — calculees,
                // justes, et jetees. La trace les montrait en clair :
                // « op_B8 console "12" (mode 2) » a l'endroit meme ou l'ecran
                // laissait un blanc apres « VITALITY  : ».
                if (_consoleMode == 2)
                {
                    var n = PrintString(sortie);
                    Texts.Add(sortie);
                    text = $"op_{op:X2} texte « {sortie} » ({n} glyphe(s))";
                    return p;
                }

                Console_(sortie);
                text = $"op_{op:X2} console « {sortie} » (mode {_consoleMode})";
                return p;
            }

            // `csprinti` (IMG:2A9F) : la chaîne est DANS le flux, terminée par
            // zéro — `lodsb` jusqu'au nul. La table la donnait pour un seul
            // octet direct : tout script qui l'emploie aurait dérivé de la
            // longueur de sa chaîne.
            case 0x25:
            {
                _consoleMode = 0;
                var texte25 = Memory.ReadCString(p);
                p += Memory.CStringLength(p);
                Console_(texte25);
                text = $"op_25 console « {texte25} »";
                return p;
            }

            // `clocate` (IMG:2ACE) place le curseur, `ctab` (IMG:2AE2) la
            // colonne seule — `ss:[0BC0]`, la ligne venant de `ss:[0BC1]`.
            case 0x27 or 0x28:
            {
                _consoleMode = 0;
                var c1 = Evaluate(ref p);
                if (op == 0x27)
                {
                    var sauve27 = Dx;
                    var c2 = Evaluate(ref p);
                    Cx = c2;
                    Dx = sauve27;
                    (_consoleX, _consoleY) = ((byte)c1, (byte)c2);
                }
                else
                {
                    _consoleX = (byte)c1;
                }

                text = $"op_{op:X2} curseur ({_consoleX}, {_consoleY})";
                return p;
            }

            // -- la saisie au clavier (IMG:29B5 / 29C4) -----------------------
            // Les deux BLOQUENT, comme l'original : une boucle sur la touche
            // suivante jusqu'à Entrée, le retour arrière effaçant le dernier
            // caractère. `csinput` rend la chaîne, `cvinput` ne prend que les
            // chiffres et le signe, puis convertit (IMG:6E9E).
            //
            // Les deux se terminent par `call 0x291b` — un octet de
            // DESTINATION que la table générée ne comptait pas. C'est par là
            // que passeront les codes du manuel.
            case 0xB0 or 0xB1:
            {
                _consoleMode = 0;
                var saisie = LireLigne(op == 0xB0);
                if (op == 0xB1)
                {
                    LastString = saisie;
                    Dx = 0;
                }
                else
                {
                    Dx = short.TryParse(saisie, out var val) ? val : (short)0;
                }

                var dSaisie = ReadDestination(ref p);
                text = $"op_{op:X2} saisie « {saisie} » {dSaisie}";
                return p;
            }

            // -- miroir de la tache (IMG:3339 / 332D / 3333) ------------------
            // `bp-3` est le drapeau que `SpawnEntity` combine au miroir des
            // couches. Trois opcodes sans operande : basculer, poser, effacer.
            case 0x99 or 0x9A or 0x9B:
            {
                var m = op switch
                {
                    0x9A => (byte)1,
                    0x9B => (byte)0,
                    _ => (byte)(Memory.ReadByte(Context - 3) ^ 1),
                };
                Memory.WriteByte(Context - 3, m);
                text = $"op_{op:X2} miroir {m}";
                return p;
            }

            // -- forme de la tache, variante a expression (IMG:48C4) ----------
            // Meme corps que `cforme` (51) : un mot en `bp-0x1A`. C'est ce champ
            // que la detection de collision lit (IMG:4C67) pour savoir si une
            // entite a une forme du tout.
            case 0xAD:
            {
                var f = Evaluate(ref p);
                Memory.WriteWord(Context - 0x1A, (ushort)f);
                text = $"op_AD forme {f}";
                return p;
            }

            // -- monde et vecteur : deux mots pris au flux --------------------
            // `cworld` (IMG:67A8) range un mot en `bp-0x22`, `csetvect`
            // (IMG:6797) en `bp-0x20`. Ni l'un ni l'autre n'evalue : le mot est
            // DIRECT dans le bytecode.
            case 0x92 or 0x8A:
            {
                var v = Memory.ReadWord(p);
                p += 2;
                Memory.WriteWord(Context - (op == 0x92 ? 0x22 : 0x20), v);
                text = $"op_{op:X2} {(op == 0x92 ? "monde" : "vecteur")} {v}";
                return p;
            }

            // -- le champ d'étoiles (IMG:5D1C / 5D75) -------------------------
            // `cbackstar` (D1) prend six expressions et remet le septième mot à
            // zéro ; `cstarring` (D2) prend les huit. Ce sont des variables du
            // segment de code, pas du contexte : elles survivent aux tâches.
            //
            // `cbackstar` fait de plus commuter deux bits de l'octet `+1` de
            // l'élément courant (`bp-0x16`, décalé de la racine) : `& 0xE7`
            // toujours, `| 0x18` si le premier mot n'est pas nul. C'est ainsi
            // que la scène apprend qu'elle a un ciel.
            case 0xD1 or 0xD2:
            {
                var combien = op == 0xD1 ? 6 : 8;
                for (var k = 0; k < combien; k++)
                    _etoiles[k] = Evaluate(ref p);
                if (op == 0xD1)
                    _etoiles[6] = 0;                      // IMG:5D4C

                if (op == 0xD1 && (short)Memory.ReadWord(Context - 0x16) is var elD1 and >= 0)
                {
                    var a = _rootContext + elD1 + 1;      // IMG:5D5C
                    var f = (byte)(Memory.ReadByte(a) & 0xE7);
                    Memory.WriteByte(a, (byte)(_etoiles[0] != 0 ? f | 0x18 : f));
                }

                text = $"op_{op:X2} etoiles [{string.Join(", ", _etoiles.Take(combien))}]";
                return p;
            }

            // -- le fond de scène (IMG:3225) ----------------------------------
            // Un octet et cinq mots. Le gestionnaire empile l'ANCIEN octet en
            // entrant et le dépile en sortant : `dx` rend donc la valeur
            // précédente, étendue de zéro, et non la nouvelle.
            case 0xDF:
            {
                var ancien = _fondScene;
                _fondScene = (byte)Evaluate(ref p);
                for (var k = 0; k < 5; k++)
                    _fondSceneParams[k] = Evaluate(ref p);
                Dx = ancien;                              // IMG:325D — `pop dx`
                text = $"op_DF fond {_fondScene} [{string.Join(", ", _fondSceneParams)}]"
                       + $" (dx = {ancien}, l'ancien)";
                return p;
            }

            // -- cdefworld (IMG:679D) : SEPT octets, pas deux -----------------
            // Un mot de deplacement, puis `rep movsb` de CINQ octets du flux
            // vers `bp + deplacement`. La table generee n'en comptait que deux :
            // les cinq suivants seraient repartis en instructions. Le §Z avait
            // relevé le gabarit sans que la table soit corrigée.
            case 0x91:
            {
                var off = (short)Memory.ReadWord(p);
                p += 2;
                for (var k = 0; k < 5; k++)
                    Memory.WriteByte(Context + off + k, Memory.ReadByte(p + k));
                p += 5;
                text = $"op_91 monde var[{off:X}] (5 o)";
                return p;
            }

            // -- cdefvect (IMG:6789) : longueur VARIABLE ----------------------
            // Un octet `n`, puis `3n + 3` octets sautes — une declaration de
            // vecteurs, que le gestionnaire ne fait que franchir. La table
            // generee disait « un octet direct » : tout script qui declare un
            // vecteur aurait derive de `3n + 3` octets a cet endroit.
            case 0x89:
            {
                var n89 = Memory.ReadByte(p);
                var pris = 1 + 3 * n89 + 3;
                p += pris;
                text = $"op_89 vecteurs ({n89}, {pris} o)";
                return p;
            }

            // -- couleurs de trace (IMG:65C6 / 65CF / 65FA) -------------------
            // Trois octets du contexte graphique : encre, fond, mode. Le trace
            // vectoriel lui-meme n'existe plus dans le portage PC (voir op_79
            // et suivants), mais ces trois-la rangent bien leur valeur.
            case 0x7D or 0xBB or 0x80:
            {
                var v = (byte)Evaluate(ref p);
                _traceEncre = op switch { 0x7D => v, _ => _traceEncre };
                _traceFond = op == 0xBB ? v : _traceFond;
                _traceMode = op == 0x80 ? v : _traceMode;
                text = $"op_{op:X2} {(op == 0x7D ? "encre" : op == 0xBB ? "fond" : "mode")} {v}";
                return p;
            }

            // -- position de la souris (IMG:675D -> IMG:129E) -----------------
            // Deux operandes, puis l'appel au pilote. `IMG:12A7` retranche UN a
            // chacun avant de les lui passer, sans condition ; le doublement de
            // l'abscisse, lui, ne vaut que hors VGA. La lecture (op_86)
            // n'ajoute rien en retour : les deux ne sont pas symetriques, et
            // c'est le binaire qui le veut.
            case 0x88:
            {
                var mx = Evaluate(ref p);
                var sauve = Dx;
                var my = Evaluate(ref p);
                Cx = my;
                Dx = sauve;
                MouseX = (short)Math.Clamp(mx - 1, 0, 319);
                MouseY = (short)Math.Clamp(my - 1, 0, 199);
                text = $"op_88 souris en ({MouseX}, {MouseY})";
                if (_espionPointeur)
                    System.Console.Error.WriteLine(
                        $"POINTEUR tic {Tick} : op_88 IMPOSE ({mx},{my}) -> "
                        + $"({MouseX},{MouseY})");
                return p;
            }

            // -- encore trois que le portage PC a vides -----------------------
            // `cdraw` (7A, IMG:64C2) et `cbox` (7B, IMG:64C9) evaluent deux
            // expressions et rendent la main : la LIGNE et le rectangle CREUX
            // n'ont pas ete portes sur PC. Le rectangle PLEIN, lui, l'a ete :
            // voir `cboxf` (7C, IMG:64D0), qui suit ces deux-la de six octets
            // dans le binaire et qui, lui, dessine. `cnoise` (6E, IMG:60D0)
            // evalue QUATRE expressions, pour rien.
            case 0x6E:
            {
                var n1 = Evaluate(ref p);
                var n2 = Evaluate(ref p);
                var n3 = Evaluate(ref p);
                var n4 = Evaluate(ref p);
                text = $"op_6E bruit ({n1}, {n2}, {n3}, {n4}) — vide dans le portage PC";
                return p;
            }
            case 0x7A or 0x7B:
            {
                var a1 = Evaluate(ref p);
                var a2 = Evaluate(ref p);
                text = $"op_{op:X2} ({a1}, {a2}) — vide dans le portage PC";
                return p;
            }

            // -- resultat suivant de la requete (IMG:4B8F) --------------------
            case 0x57:
            {
                Dx = _queryPos < _queryResults.Count ? (short)_queryResults[_queryPos] : (short)-1;
                if (Dx >= 0)
                    _queryPos++;
                var d57 = ReadDestination(ref p);
                text = $"op_57 suivant -> {Dx} {d57}";
                return p;
            }

            // -- resultat precedent (IMG:4BA4) --------------------------------
            // Le curseur recule d'une case et rend ce qu'il y trouve. Au debut
            // de la table (`cmp bx, 0x1E7E`), il n'y a rien : -1.
            case 0x58:
            {
                Dx = -1;
                if (_queryPos > 0)
                {
                    _queryPos--;
                    Dx = (short)_queryResults[_queryPos];
                }

                var d58 = ReadDestination(ref p);
                text = $"op_58 precedent -> {Dx} {d58}";
                return p;
            }

            // -- rembobinage (IMG:4BC4) ---------------------------------------
            // Le meme point d'arrivee que toutes les requetes : curseur au
            // debut, puis le premier resultat. La table, elle, ne bouge pas.
            case 0x60:
            {
                _queryPos = 0;
                Dx = _queryResults.Count > 0 ? (short)_queryResults[0] : (short)-1;
                if (Dx >= 0)
                    _queryPos++;
                var d60 = ReadDestination(ref p);
                text = $"op_60 premier -> {Dx} {d60}";
                return p;
            }

            // -- valeur jumelle du dernier resultat (IMG:4BCD) ----------------
            // La table de requete en porte une seconde, decalee de 0x100.
            // Trois instructions du binaire l'atteignent, et trois seulement :
            // `IMG:4CEF` l'ECRIT (la recherche de contact y range le masque de
            // la forme touchee), `IMG:50E5` la LIT a tort (§AI, le defaut de
            // `cfindmat`), et celle-ci la lit comme il faut. Les recherches par
            // distance n'y touchent pas : leurs distances vont dans une table a
            // part, `ss:[0x2480]`, qui ne sert qu'au tri. Ce que rend `cmatent`
            // est donc une MATIERE, pas une distance.
            //
            // L'opcode lit la case **precedant** le curseur, c'est-a-dire celle
            // du dernier resultat rendu — sans deplacer le curseur.
            case 0xE1:
            {
                Dx = _queryPos > 0 ? ValeurJumelle(_queryPos - 1) : (short)0;
                var dE1 = ReadDestination(ref p);
                text = $"op_E1 valeur du resultat -> {Dx} {dE1}";
                return p;
            }

            // -- « toutes les entites » (IMG:570B) ----------------------------
            // Un seul octet de drapeau, ss:[0C96], et rien d'autre. Sans lui,
            // chaque requete de la famille s'arrete a son premier resultat ;
            // avec lui, elle remplit la table. Il ne vaut que pour la requete
            // qui suit : celle-ci le consomme, et l'ordonnanceur le remet a
            // zero a chaque tour de tache (IMG:0264F).
            case 0x67:
            {
                _queryAll = true;
                text = "op_67 toutes les entites";
                return p;
            }

            // -- toute la chaine d'objets (IMG:51AF) --------------------------
            // La requete la plus simple de la famille : aucun critere. Elle
            // parcourt la chaine a partir du **maillon suivant la racine**
            // (`sub bx,bx` puis `bx = es:[bx+si+4]` d'entree de boucle) et
            // range chaque entree rencontree. Le drapeau ne la concerne pas :
            // sa boucle ne le consulte jamais.
            case 0x9C:
            {
                _queryResults.Clear();
                    var table9C = Layout.ObjectTableOffset;
                var e9C = 0;
                while (true)
                {
                    e9C = Memory.ReadWord(table9C + e9C + 4);
                    if (e9C == 0)
                        break;

                    AjouterResultat((ushort)e9C);
                }

                CloreRequete();
                var d9C = ReadDestination(ref p);
                text = $"op_9C liste ({_queryResults.Count - 1} entite(s)) -> {Dx} {d9C}";
                return p;
            }

            // -- charger une ressource (IMG:2DBD -> IMG:078F9) ----------------
            // Le chargeur : deja chargee ? -> rien (IMG:0790C). Sinon le fichier
            // est decompresse a l'adresse de chargement courante, son premier mot
            // doit etre l'identifiant demande (IMG:07981), et IMG:08182
            // l'enregistre dans la table triee en avancant l'adresse.
            case 0x45:
            {
                var id = Memory.ReadWord(p);
                p += 2;
                if (id == 0)
                {
                    text = "op_45 (id nul)";
                    return p;
                }

                var name = Memory.ReadCString(p);
                p += Memory.CStringLength(p);

                if (_resources.Any(r => r.Id == id))
                {
                    text = $"op_45 {id:X} \"{name}\" (deja chargee)";
                    return p;
                }

                if (GameDirectory is null)
                    throw new InvalidDataException("op_45 sans repertoire de jeu");

                var path = FindGameFile(name);
                if (path is null)
                    throw new InvalidDataException($"op_45 : fichier « {name} » introuvable");

                var data = IoArchive.Load(path).Data;
                Memory.Write(_loadPtr, data);

                // IMG:0797E..079A3 — c'est le PREMIER MOT DU FICHIER qui fait
                // foi, pas l'identifiant demande.
                //
                // Le chargeur compare les deux (`IMG:07981`) ; s'ils different
                // il cherche le declare (`IMG:8106`) et n'inscrit que s'il est
                // absent. Et `IMG:81AB` — l'inscription — relit `[bx]`, donc le
                // mot du fichier. Inscrire le demande etait une erreur de
                // lecture de notre part, et elle avait un cout precis :
                // `messagee.IO` est demande sous `63` mais se declare `0E`, si
                // bien que le `op_40` du script sur la ressource `0E` la
                // trouvait ABSENTE. Le script des messages n'existait donc
                // jamais — et c'est lui qui met en forme les valeurs de la
                // fiche de personnage : niveau, experience, or.
                var declared = Memory.ReadWord(_loadPtr);
                if (declared != id)
                {
                    _trace.Note($"op_45 : « {name} » demande {id:X}, se declare {declared:X}"
                                + " — c'est le declare qui compte");
                    if (_resources.Any(r => r.Id == declared))
                    {
                        text = $"op_45 {id:X} \"{name}\" (declare {declared:X}, deja chargee)";
                        return p;
                    }
                }

                var at = _loadPtr;
                var pris = (data.Length + 15) & ~15;
                _resources.Add((declared, at, pris));
                _loadPtr += pris;
                text = $"op_45 {id:X} \"{name}\" -> {at:X5} ({data.Length} o)"
                       + (declared != id ? $" [ressource {declared:X}]" : "");
                _trace.Note(text);
                return p;
            }

            // -- champs de l'élément courant (IMG:2EFF..IMG:3052) -------------
            // Ces opcodes règlent la projection : origine écran, rectangle,
            // matrice, échelle. Seul op_C0 vise l'élément courant ; les autres
            // écrivent à la base du contexte racine, sans y ajouter l'élément —
            // c'est ce que fait le code d'origine, `add bx, ax` n'y est pas.
            case 0xC0 or 0xC1 or 0xC2:
            {
                var a = Evaluate(ref p);
                var b = Evaluate(ref p);
                Cx = b;
                var elem = Memory.ReadWord(Context - 0x16);
                if (elem != 0)
                {
                    var champ = op switch { 0xC0 => 0x0A, 0xC1 => 0x0E, _ => 0x12 };
                    var v = _rootContext + (op == 0xC0 ? elem : 0);
                    Memory.WriteWord(v + champ, (ushort)a);
                    Memory.WriteWord(v + champ + 2, (ushort)b);
                    Memory.WriteByte(v, (byte)(Memory.ReadByte(v) | 0x80));
                }

                text = $"op_{op:X2} element ({a}, {b})";
                return p;
            }

            // IMG:2F61 / IMG:2F8F — les deux premières lignes de la matrice de
            // l'élément (+0x20..+0x22 et +0x23..+0x25). Le facteur +0x24 est
            // celui que la projection simple emploie (voir Project).
            case 0xC3 or 0xC4:
            {
                var a = Evaluate(ref p);
                var b = Evaluate(ref p);
                var c = Evaluate(ref p);
                var elem = Memory.ReadWord(Context - 0x16);
                if (elem != 0)
                {
                    var v = _rootContext + elem;
                    var champ = op == 0xC3 ? 0x20 : 0x23;
                    Memory.WriteByte(v + champ, (byte)a);
                    Memory.WriteByte(v + champ + 1, (byte)b);
                    Memory.WriteByte(v + champ + 2, (byte)c);
                    Memory.WriteByte(v, (byte)(Memory.ReadByte(v) | 0x80));
                }

                text = $"op_{op:X2} matrice ({a}, {b}, {c})";
                return p;
            }

            // IMG:3025 — perspective : +0x1D le décalage, +0x1E le palier de
            // détail (moins un), +0x1F un drapeau. +0x1D négatif = orthographie.
            case 0xC5:
            {
                var a = Evaluate(ref p);
                var b = Evaluate(ref p);
                Cx = b;
                var c = Evaluate(ref p);
                var elem = Memory.ReadWord(Context - 0x16);
                if (elem != 0)
                {
                    var v = _rootContext + elem;
                    Memory.WriteByte(v + 0x1D, (byte)a);
                    Memory.WriteByte(v + 0x1E, (byte)(b - 1));
                    Memory.WriteByte(v + 0x1F, (byte)c);
                    Memory.WriteByte(v, (byte)(Memory.ReadByte(v) | 0x80));
                }

                text = $"op_C5 perspective ({a}, {b}, {c})";
                return p;
            }

            // IMG:3052 — l'échelle (+0x1C). Le gestionnaire écrit aussi l'octet
            // d'état depuis cx, laissé par l'opérande précédente, puis pose 0x80.
            case 0xC6:
            {
                var a = Evaluate(ref p);
                var elem = Memory.ReadWord(Context - 0x16);
                if (elem != 0)
                {
                    var v = _rootContext;
                    Memory.WriteByte(v + 0x1C, (byte)a);
                    Memory.WriteByte(v, (byte)((byte)Cx | 0x80));
                }

                text = $"op_C6 echelle ({a})";
                return p;
            }

            // -- données littérales dans le flux (IMG:58BC) -------------------
            // `déplacement, compte` puis (compte − 1) octets copiés tels quels
            // dans la variable : l'initialiseur de tableau du compilateur.
            case 0x6F:
            {
                var off = (short)Memory.ReadWord(p);
                var n = Memory.ReadWord(p + 2) - 1;       // IMG:58C5 : dec cx
                p += 4;
                for (var k = 0; k < n; k++)
                    Memory.WriteByte(Context + off + k, Memory.ReadByte(p + k));
                p += n;
                text = $"op_6F donnees var[{off:X}] ({n} o)";
                return p;
            }

            // -- lecture et ecriture de fichier (IMG:6408 / IMG:643C) ---------
            // `variable, taille` ; l'appel est INT 21h AH=3Fh ou AH=40h sur le
            // descripteur ss:[0BBE].
            //
            // Et une chose qu'aucun `.FIC` n'annonce : **les mots y sont gros-
            // boutistes**. Ces fichiers datent de 1986-87 — ils viennent de
            // l'Atari ST, 68000. Le portage PC les retourne a la volee quand la
            // variable de destination est un tableau de mots, ce que dit l'octet
            // de taille d'element range juste avant elle :
            //
            //   IMG:06427   cmp byte ptr [si-2], 2   ; taille d'element
            //   IMG:06433   lodsw / xchg ah,al / stosw
            //
            // La lecture retourne apres coup, l'ecriture retourne avant puis
            // remet en place (IMG:0645E et IMG:06485) — le tampon est la
            // variable elle-meme, il faut donc la rendre intacte.
            case 0x77 or 0x78:
            {
                var addr = InlineVariable(ref p);
                var n = Memory.ReadWord(p);
                p += 2;

                // La taille d'element vit en `variable - 2` (cf. IndexedAddress).
                var mots = Memory.ReadByte(addr - 2) == 2;

                void Retourner(int combien)
                {
                    for (var k = 0; k + 1 < combien; k += 2)
                    {
                        var lo = Memory.ReadByte(addr + k);
                        Memory.WriteByte(addr + k, Memory.ReadByte(addr + k + 1));
                        Memory.WriteByte(addr + k + 1, lo);
                    }
                }

                var fait = 0;
                if (_fichier is { } f)
                {
                    if (op == 0x77)
                    {
                        var tampon = new byte[n];
                        fait = f.Read(tampon, 0, n);
                        for (var k = 0; k < fait; k++)
                            Memory.WriteByte(addr + k, tampon[k]);
                        if (mots)
                            Retourner(fait);              // IMG:0642D : cx = ax >> 1
                    }
                    else
                    {
                        if (mots)
                            Retourner(n);
                        for (var k = 0; k < n; k++)
                            f.WriteByte(Memory.ReadByte(addr + k));
                        if (mots)
                            Retourner(n);
                        fait = n;
                    }
                }

                text = $"op_{op:X2} {(op == 0x77 ? "lit" : "ecrit")} {fait}/{n} o en {addr:X5}"
                       + (mots ? " (mots retournes)" : "");
                if (Environment.GetEnvironmentVariable("ISHAR_FICHIERS") == "1")
                    System.Console.Error.WriteLine(
                        $"FICHIER tic {Tick} : op_{op:X2} {(op == 0x77 ? "lit" : "ecrit")} "
                        + $"{fait}/{n} o en {addr:X5}");
                return p;
            }

            // op_71 `cfclose` (IMG:63A8).
            case 0x71:
                _fichier?.Dispose();
                _fichier = null;
                text = "op_71 ferme";
                return p;

            // -- son -----------------------------------------------------------
            // op_9D `csound` (IMG:62BB) et op_9E `cmsound` (IMG:6370, qui n'en
            // diffère que par ss:[0C15] = 1, le drapeau « bloc de la racine »).
            // Cinq opérandes : le bloc, puis la période (ss:[0CC9]), la priorité
            // (ss:[0CD1]), un mot (ss:[0E0E]) et la cadence (ss:[0E0D]) — nulle,
            // c'est celle du bloc qui sert (IMG:0630E).
            case 0x9D or 0x9E:
            {
                var bloc = Evaluate(ref p);
                var periode = Evaluate(ref p);
                var priorite = (sbyte)Evaluate(ref p);
                var mot = Evaluate(ref p);
                var cadence = (byte)Evaluate(ref p);

                Echantillon? ech = null;
                if (ResolveBlock(bloc, op == 0x9E) is { } adresse)
                    ech = Echantillon.Lire(Memory, adresse, cadence);

                if (ech is { } son)
                {
                    var pris = Son.Jouer(son, priorite);   // IMG:08805 — l'arbitrage
                    text = $"op_{op:X2} son bloc {bloc} : {son.Donnees.Length} o a "
                           + $"{son.Cadence} Hz, priorite {priorite}"
                           + (pris ? "" : " — REFUSE (priorite trop basse)");
                }
                else
                {
                    text = $"op_{op:X2} son (bloc {bloc} ; {periode}, {priorite}, {mot}, {cadence})";
                }

                return p;
            }

            // op_DC `ccancall` (IMG:5C2C) et op_50 `cerasall` (IMG:3ADB) :
            // effacent TOUT ce que le script a posé, sans le tuer. Même corps
            // que la fin de tâche, sans le déchaînement de l'entrée d'objet.
            // Les deux ne diffèrent que par le drapeau `ferase`, qui décide si
            // le fond est repeint sous les sprites — mécanisme non porté.
            case 0xDC or 0x50:
            {
                var n = ViderEnregistrements(Context);
                text = $"op_{op:X2} efface tout : {n} entite(s)";
                if (_espionEnr)
                    System.Console.Error.WriteLine(
                        $"ENR tic {Tick} : op_{op:X2} efface tout -> {n} (contexte {Context:X5})");
                return p;
            }

            // op_D5 `cquality` : le niveau de détail demandé. Rien ne le lit
            // encore — le rendu ne propose pas de variante — mais l'opérande
            // doit être consommé et la valeur retenue.
            case 0xD5:
            {
                _qualite = (byte)Evaluate(ref p);
                text = $"op_D5 qualite {_qualite}";
                return p;
            }

            // op_6D `cding` (IMG:5EA7) : quatre opérandes — priorité, volume,
            // fréquence, durée. Une durée nulle ne joue rien (IMG:5ED0). La
            // fréquence est un diviseur du canal 2 du PIT, auquel le pilote
            // ajoute 0x64 (IMG:08C35) ; le volume décroît linéairement sur la
            // durée (`dvolson = volson / longson`).
            case 0x6D:
            {
                var priorite = Evaluate(ref p);
                var volume = Evaluate(ref p);
                var frequence = Evaluate(ref p);
                var duree = Evaluate(ref p);
                if (duree != 0)
                    Son.SousVerrou(() => Son.Bip(frequence + 0x64, volume, duree));

                text = $"op_6D bip (prio {priorite}, volume {volume}, "
                       + $"diviseur {frequence + 0x64}, duree {duree})";
                return p;
            }

            // op_A1 `cdelsound` (IMG:06379) : `lcall 0:8ADB` — le pilote coupe.
            case 0xA1:
                Son.Taire();
                text = "op_A1 son coupe";
                return p;

            // op_98 `csetvolum` (IMG:060DD) : ss:[0DFE] et ss:[0CDB].
            case 0x98:
            {
                var volume = (byte)Evaluate(ref p);
                Son.Volume = volume;                      // ss:[0DFE] — les bruitages
                Son.SousVerrou(() => Son.Lecteur.PoserVolume(volume));  // ss:[0CDB]
                text = $"op_98 volume {volume}";
                return p;
            }

            // op_97 `ccadence` (IMG:060EB) : la cadence de la musique, passée au
            // pilote par `lcall 0:8B9E`.
            case 0x97:
            {
                Son.Cadence = Evaluate(ref p);
                text = $"op_97 cadence {Son.Cadence}";
                return p;
            }

            // op_95 `cmusic` (IMG:06219) : le premier opérande est le bloc de
            // musique — le gestionnaire le résout aussitôt (`call 0x60F6`) et
            // teste son type. Mais il en consomme **six** en tout, ce que le
            // différentiel a tranché : la référence avance de 15 octets là où un
            // seul opérande n'en aurait pris que 3. Le format de ces blocs —
            // types 0x02 et 0x04 dans `IBOISHAR.IO` — n'est pas encore décodé ;
            // on retient le numéro demandé et on consomme le reste justement.
            // `cmmusic` (AC, IMG:6210) est le même, précédé de `ss:[0C15] = 1` :
            // le bloc se cherche alors dans la table de la RACINE et non dans
            // celle de la tâche. Les deux gestionnaires se rejoignent en
            // IMG:621F, d'où le cas commun.
            case 0x95 or 0xAC:
            {
                var racineMusique = op == 0xAC;
                Son.BlocMusique = Evaluate(ref p);
                var reglages = new short[5];
                for (var k = 0; k < reglages.Length; k++)
                    reglages[k] = Evaluate(ref p);

                // IMG:0622B — seuls les types 0, 3 et 4 se jouent ; les autres
                // consomment leurs opérandes et repartent. IBOISHAR n'emploie
                // que le type 4, celui du lecteur de module.
                var partition = ResolveBlock(Son.BlocMusique, racineMusique);
                var type = partition is { } b ? Memory.ReadByte(b) : -1;
                if (type is 0 or 3 or 4 && partition is { } bloc)
                {
                    // IMG:0623C : `add di, 6` — la partition commence là.
                    var taille = Math.Min(0x40000, Memory.Size - (bloc + 6));
                    var donnees = new byte[taille];
                    for (var k = 0; k < taille; k++)
                        donnees[k] = Memory.ReadByte(bloc + 6 + k);

                    Son.SousVerrou(() => Son.Lecteur.Demarrer(
                        donnees, reglages[0], reglages[1],
                        reglages[2], reglages[3], reglages[4]));

                    text = $"op_95 musique bloc {Son.BlocMusique} type {type} : "
                           + $"volume {reglages[0]}, tempo {reglages[1]}, "
                           + $"attaque {reglages[2]}, duree {reglages[3]}, chute {reglages[4]}"
                           + $" ; {donnees[0]} motifs";
                }
                else
                {
                    text = $"op_95 musique bloc {Son.BlocMusique} type {type} — ignoree";
                }

                return p;
            }

            // op_96 `cdelmusic` (IMG:0629B) : un opérande vers ss:[0CE6], puis
            // `lcall 0:8A4D` — la musique s'arrête.
            case 0x96:
            {
                var v = Evaluate(ref p);
                Son.BlocMusique = -1;
                Son.SousVerrou(() => Son.Lecteur.Eteindre(v));
                text = $"op_96 musique : fondu sur {v} tic(s)";
                return p;
            }

            // op_CD `cinstru` / op_CE `cminstru` (IMG:061A1 / IMG:06198) : trois
            // opérandes. L'ordre se lit dans les dépilements de IMG:061C2 —
            // `pop dx` reprend le second, `pop bx` le premier : le premier est
            // la CASE (masquée par 0x1F, IMG:061E9), le second le BLOC, le
            // troisième une valeur rangée en [+4] de l'entrée.
            case 0xCD or 0xCE:
            {
                var caseTimbre = Evaluate(ref p);
                var blocTimbre = Evaluate(ref p);
                var valeur = Evaluate(ref p);

                var timbre = ResolveBlock(blocTimbre, op == 0xCE) is { } adr
                    ? Timbre.Lire(Memory, adr)
                    : null;

                Son.SousVerrou(() => Son.Lecteur.PoserTimbre(caseTimbre, timbre));
                text = timbre is null
                    ? $"op_{op:X2} timbre ({caseTimbre}, {blocTimbre}, {valeur})"
                    : $"op_{op:X2} timbre {caseTimbre} <- bloc {blocTimbre} : "
                      + $"{timbre.Donnees.Length} ech. sur {(timbre.QuatreBits ? 4 : 8)} bits, "
                      + $"boucle {timbre.LongueurBoucle}";
                return p;
            }

            // IMG:5DB8 / IMG:5DFF — quatre operandes chacun (et non cinq).
            case 0x6B or 0x6C:
            {
                var a = Evaluate(ref p);
                var b = Evaluate(ref p);
                var c = Evaluate(ref p);
                var e = Evaluate(ref p);
                text = $"op_{op:X2} ({a}, {b}, {c}, {e})";
                return p;
            }

            // IMG:7D4E — deux operandes puis IMG:39F5 (resolution de bloc).
            case 0xE2:
            {
                var a = Evaluate(ref p);
                var b = Evaluate(ref p);
                text = $"op_E2 ({a}, {b})";
                return p;
            }

            // IMG:3C3B — un operande.
            case 0x5F:
            {
                var a = Evaluate(ref p);
                text = $"op_5F ({a})";
                return p;
            }

            // IMG:2DA7 — la tâche courante se termine. Depuis la racine
            // (ss:[0B02] nul) c'est la fin du programme (IMG:25E1).
            case 0x44:
            {
                var entry = ObjectEntry(Context);
                if (entry <= 0)
                {
                    text = "op_44 fin du programme";
                    Finished = true;
                    throw new TaskYield();
                }

                KillTask(entry, '4');
                text = $"op_44 fin de la tache {entry}";
                throw new TaskYield();
            }

            // IMG:2D80 — le corps de op_DE, sans le drapeau ss:[0BF3].
            case 0x41:
            {
                var poignee = Evaluate(ref p);
                if (poignee > 0)
                    KillTask(poignee, '1');
                text = $"op_41 fin de tache ({poignee})";
                return p;
            }

            // -- champs d'une variable, adresse en clair (IMG:306E..IMG:3142) --
            // L'adresse precede les operandes : un mot relatif au contexte
            // courant, ou zero puis un mot relatif au contexte racine.
            case 0xE3 or 0xE4 or 0xE5:
            {
                var addr = InlineVariable(ref p);
                var n = op switch { 0xE3 => 7, 0xE4 => 6, _ => 4 };
                var vals = new short[n];
                for (var k = 0; k < n; k++)
                    vals[k] = Evaluate(ref p);
                text = $"op_{op:X2} var {addr:X5} ({string.Join(", ", vals)})";
                return p;
            }

            // -- table de saut indexée (IMG:5768) ----------------------------
            // Le frère de op_2E : opérande, octet de compte, alignement sur mot
            // pair, un mot de biais, puis compte+1 déplacements. L'indice est
            // `opérande + biais` ; hors de [0, compte] on saute la table.
            // Chaque déplacement est relatif à l'octet qui le suit.
            case 0x2F:
            {
                var v = Evaluate(ref p);
                int n = Memory.ReadByte(p++);
                if ((p & 1) != 0)                         // IMG:5771 : test si,1
                    p++;

                var idx = v + (short)Memory.ReadWord(p);
                if (idx < 0 || idx > n)                   // IMG:577A / 577E
                {
                    p += 4 + 2 * n;
                    text = $"op_2F table ({v}) : {idx} hors de [0,{n}]";
                    return p;
                }

                p += 2 + 2 * idx;                         // le déplacement de l'entrée
                p += (short)Memory.ReadWord(p) + 2;
                text = $"op_2F table ({v}) -> entree {idx} en {p:X5}";
                return p;
            }

            // -- fin de tache et decharge de ressource (IMG:2D76 / IMG:2DE5) --
            // op_DE evalue une poignee de tache et la tue (IMG:837D) ; op_3D
            // lit un identifiant et decharge la ressource : `IMG:02DE5` range
            // le mot en `ss:[0B04]` et SAUTE en `IMG:0803B`, qui choisit la
            // plage a reprendre puis appelle le compactage `IMG:07EE3`.
            case 0xDE:
            {
                var poignee = Evaluate(ref p);            // IMG:2D80 : call 69A9
                if (poignee > 0)
                    KillTask(poignee, 'D');
                text = $"op_DE fin de tache ({poignee})";
                return p;
            }
            case 0x3D:
            {
                var id = Memory.ReadWord(p);              // IMG:2DE5 : lodsw
                p += 2;

                // IMG:08048 — l'identifiant reserve ne decharge rien.
                if (id == 0xFFFF)
                {
                    text = "op_3D decharge (identifiant nul)";
                    return p;
                }

                // IMG:08050 — une tache ne decharge pas SON PROPRE programme :
                // le compactage lui retirerait le bytecode sous les pieds.
                // C'est aussi ce qui garantit que la passe des taches ne tue
                // jamais la tache courante, et que le `p` recale plus bas
                // designe toujours du code vivant.
                if (Memory.ReadWord(Context - 0x10) == id)
                {
                    text = $"op_3D decharge la ressource {id:X} (la sienne — refuse)";
                    _trace.Note(text);
                    return p;
                }

                var res = _resources.FindIndex(r => r.Id == id);
                if (res < 0)                              // IMG:0805C : IMG:08106 n'a rien trouve
                {
                    text = $"op_3D decharge la ressource {id:X} (absente)";
                    _trace.Note(text);
                    return p;
                }

                // IMG:08078..08099 — la plage reprise va du debut de la
                // ressource au debut de la SUIVANTE, et jusqu'a l'adresse de
                // chargement s'il n'y en a pas au-dessus. Ce n'est pas la
                // longueur declaree : un bloc rétréci (`IMG:07D4E`) laisse la
                // sienne perimee, et c'est le voisin qui fait foi.
                var adresse = _resources[res].Address;
                var dessus = _loadPtr;
                foreach (var r in _resources)
                    if (r.Address > adresse && r.Address < dessus)
                        dessus = r.Address;

                var longueur = dessus - adresse;
                _resources.RemoveAt(res);                 // IMG:07F4C : l'entree d'atprog
                var recale = Compacter(adresse, longueur, id);
                p -= recale;                              // le `script->pc -= length` du temoin
                text = $"op_3D decharge la ressource {id:X} : {longueur} o repris en {adresse:X5}"
                       + (recale != 0 ? $", PC recale de {recale} o" : "");
                _trace.Note(text);
                return p;
            }

            // -- objet-tache depuis une ressource chargee (IMG:2CE2) ---------
            // C'est le declencheur d'origine : op_45 amene le fichier en
            // memoire, op_40 en fait une tache. La ressource est retrouvee par
            // identifiant (IMG:8106), l'objet insere dans la table (IMG:8224),
            // puis il herite des champs de son createur — dont l'element
            // courant (bp-0x16), sans lequel rien de ce qu'il cree ne serait
            // trace. La valeur produite est le numero d'entree, rangee par
            // l'octet de destination (IMG:2D73 : jmp 291B).
            // `cwlive` (3C, IMG:2CCE) est `clive` (40, IMG:2CE2) précédé d'un
            // décalage : le centre d'une forme, lu par IMG:48CC, s'ajoute à la
            // position dont la nouvelle tâche hérite (IMG:2D43). L'opérande se
            // lit AVANT l'identifiant de ressource.
            case 0x3C or 0x40:
            {
                short ox = 0, oy = 0, oz = 0;
                if (op == 0x3C)
                    (ox, oy, oz) = VecteurForme(ref p);

                var id = Memory.ReadWord(p);
                p += 2;

                var res = _resources.FirstOrDefault(r => r.Id == id);
                if (res.Address == 0)
                {
                    Dx = -1;                                  // IMG:2CFD
                    var absent = ReadDestination(ref p);
                    text = $"op_{op:X2} ressource {id:X} absente {absent}";
                    return p;
                }

                var createur = Context;
                var (entry, bp) = SpawnObject(res.Address);

                // IMG:2D0C..2D6E — l'heritage, champ par champ.
                foreach (var off in new[] { 0, 2, 4, -0x16, -0x22 })
                    Memory.WriteWord(bp + off, Memory.ReadWord(createur + off));
                foreach (var off in new[] { 9, 0x0A, 0x0B })
                    Memory.WriteByte(bp + off, Memory.ReadByte(createur + off));
                Memory.WriteWord(bp - 0x28, Memory.ReadWord(createur - 0x0E));
                Memory.WriteWord(bp - 0x2A, Memory.ReadWord(bp - 0x0E));

                // IMG:2D43 — nul pour `clive`, le vecteur pour `cwlive`.
                Memory.WriteWord(bp, (ushort)(Memory.ReadWord(bp) + ox));
                Memory.WriteWord(bp + 2, (ushort)(Memory.ReadWord(bp + 2) + oy));
                Memory.WriteWord(bp + 4, (ushort)(Memory.ReadWord(bp + 4) + oz));

                Dx = (short)entry;
                var d40 = ReadDestination(ref p);
                text = $"op_{op:X2} tache depuis la ressource {id:X} -> entree {entry}, "
                       + $"contexte {bp:X5}"
                       + (op == 0x3C ? $", decale de ({ox},{oy},{oz})" : "")
                       + $" {d40}";
                _trace.Note(text);
                return p;
            }

            // -- element courant et visibilite (IMG:2EF3 / 325F) --------------
            case 0x47:                                    // es:[bp-0x16] = mot
            {
                var v = Memory.ReadWord(p);
                p += 2;
                Memory.WriteWord(Context - 0x16, v);
                text = $"op_47 element {v:X}";
                return p;
            }
            // op_4F `cclosesc` : cache la scene — le complement de op_4E.
            case 0x4F:
            {
                var id = (short)Memory.ReadWord(p);
                p += 2;
                var e4F = _rootContext + id;
                Memory.WriteByte(e4F, (byte)(Memory.ReadByte(e4F) | 0x40));
                text = $"op_4F cache var[{id:X}]";
                return p;
            }

            case 0x4E:                                    // montrer : ~0x40, |0x80
            {
                var id = Memory.ReadWord(p);
                p += 2;
                var v = _rootContext + id;
                Memory.WriteByte(v, (byte)((Memory.ReadByte(v) & 0xBF) | 0x80));
                text = $"op_4E montrer var[{id:X}]";
                return p;
            }

            // -- indicateurs d'affichage (IMG:58D5 / 3A84 / 3A7A) -------------
            case 0xD7:
            {
                var v = Evaluate(ref p);
                text = $"op_D7 palette-mode ({v})";      // ss:[0BF4] = dl, ss:[0BF5] = 1
                return p;
            }
            // -- effacer les entites d'une priorite (IMG:3A84 / IMG:3A7A) -----
            // Ce n'est pas un « plan » : l'operande devient la priorite courante
            // (ss:[0C0E]) puis la boucle IMG:3A92 cherche, tant qu'il y en a, un
            // enregistrement de la cle (element courant, cette priorite) et le
            // passe a IMG:3AFA — qui le marque « a retirer » (etat 1) et le sort
            // de la liste de la tache. La passe de mise a jour le libere ensuite.
            // Ici les deux temps sont fondus : l'enregistrement quitte aussi la
            // chaine d'affichage et retourne a la liste libre tout de suite. Il
            // disparait donc une image plus tot qu'a l'origine.
            // op_DD est le meme, precede de ss:[0BF3] = 1 (IMG:3A7A).
            case 0x4B or 0xDD:
            {
                var prio = Evaluate(ref p);
                var element = (short)Memory.ReadWord(Context - 0x16);
                var efface = 0;
                while (FindRecordSlot(element, (sbyte)prio) is { Exact: true } trouve)
                {
                    UnlinkRecord(trouve.Prev, trouve.Rec, element);
                    efface++;
                    if (efface > 600)
                        break;
                }

                text = $"op_{op:X2} efface la priorite {prio} : {efface} entite(s)";
                if (_espionEnr)
                    System.Console.Error.WriteLine(
                        $"ENR tic {Tick} : op_{op:X2} efface prio {prio} -> {efface} "
                        + $"(contexte {Context:X5})");
                return p;
            }


            // -- texte (IMG:2A78 / IMG:2994) ---------------------------------
            // op_BF pose la position et la priorite du prochain texte dans les
            // memes globales que le spawn (ss:[0C02..0C0E]) ; op_B9 evalue une
            // chaine et l'imprime (IMG:2ABE : ss:[0C58] -> IMG:2C77).
            case 0xBF:
            {
                _spawnX = Evaluate(ref p);                // ss:[0C02]
                _spawnY = Evaluate(ref p);                // ss:[0C04]
                _spawnZ = Evaluate(ref p);                // ss:[0C06]
                _spawnPrio = Evaluate(ref p);             // ss:[0C0E]
                text = $"op_BF texte en ({_spawnX}, {_spawnY}, {_spawnZ}) prio {_spawnPrio}";
                return p;
            }
            case 0xB9:
            {
                var debutB9 = p;
                Evaluate(ref p);                          // IMG:69B5 — l'operande chaine
                var n = PrintString(LastString);
                Texts.Add(LastString);
                text = $"op_B9 texte « {LastString} » ({n} glyphe(s))";
                if (_octetsExpression)
                {
                    var oB9 = new System.Text.StringBuilder();
                    for (var k = debutB9; k < p && k < debutB9 + 16; k++)
                        oB9.Append($"{Memory.ReadByte(k):X2} ");
                    text += $" [{oB9.ToString().TrimEnd()}]"
                            + $" police({_fontFirstChar}+{_fontCount},bloc {_fontFirstBlock})";
                }

                return p;
            }

            // IMG:296B — les paramètres de la police : premier code, premier
            // bloc, avance horizontale, avance verticale, nombre de glyphes.
            case 0xBA:
            {
                _fontFirstChar = Evaluate(ref p);         // ss:[0BA8]
                _fontFirstBlock = Evaluate(ref p);        // ss:[0BA0]
                _fontAdvanceX = (byte)Evaluate(ref p);    // ss:[0BA2]
                _fontAdvanceY = (byte)Evaluate(ref p);    // ss:[0BA4]
                _fontCount = Evaluate(ref p);             // ss:[0BA6]
                text = $"op_BA police (codes {_fontFirstChar}+{_fontCount}, "
                       + $"blocs depuis {_fontFirstBlock}, avance {_fontAdvanceX}x{_fontAdvanceY})";
                return p;
            }

            // -- creation de taches (famille IMG:333F..3415) ------------------
            // Les huit variantes ne different que par les drapeaux ss:[0C15] /
            // ss:[0C12] et par la presence des operandes de position. Le corps
            // commun (IMG:3415) resout le bloc enfant via la table +0x0E du bloc
            // courant et cree une tache par descripteur. L'effet — le
            // multitache — n'est pas encore porte ; la consommation est exacte.
            // Huit variantes (IMG:333F..3401) : avec ou sans position, miroir
            // inverse (bp-3 ^ 1), et resolution relative (ss:[0C15]).
            case 0x48 or 0xA6 or 0xA8 or 0xAA:            // bloc seul
            {
                var blk = Evaluate(ref p);
                var mir = (op is 0xA6) ^ (Memory.ReadByte(Context - 3) != 0);
                _spawnX = _spawnY = _spawnZ = _spawnPrio = 0;   // IMG:3350
                var n48 = SpawnEntity(0, 0, 0, blk, 0, mir);
                text = $"op_{op:X2} entite (bloc {blk}) x{n48}";
                return p;
            }
            case 0x49 or 0xA7 or 0xA9 or 0xAB:            // x, y, z, bloc, priorite
            {
                var x = Evaluate(ref p);
                var y = Evaluate(ref p);
                var z = Evaluate(ref p);
                var blk = Evaluate(ref p);
                // IMG:3398 : call 699E — le 5e operande va dans cx, dx est
                // preserve (push dx / call 69A6 / mov cx,dx / pop dx).
                var savedDx = Dx;
                var prio = Evaluate(ref p);
                Cx = prio;
                Dx = savedDx;
                var mir = (op is 0xA7 or 0xAB) ^ (Memory.ReadByte(Context - 3) != 0);
                (_spawnX, _spawnY, _spawnZ, _spawnPrio) = (x, y, z, prio);   // IMG:3380
                var n49 = SpawnEntity(x, y, z, blk, prio, mir);
                text = $"op_{op:X2} entite ({x},{y},{z}, bloc {blk}, prio {prio}) x{n49}";
                return p;
            }

            // -- champs de l'element courant (IMG:2E9B) -----------------------
            case 0x38:
            {
                var a1 = Evaluate(ref p);
                var a2 = Evaluate(ref p);
                var a3 = Evaluate(ref p);
                var v = _rootContext + Memory.ReadWord(Context - 0x16);
                Memory.WriteWord(v + 0x2A, (ushort)a1);
                Memory.WriteWord(v + 0x2C, (ushort)a2);
                Memory.WriteWord(v + 0x2E, (ushort)a3);
                Memory.WriteByte(v, (byte)(Memory.ReadByte(v) | 0x80));
                text = $"op_38 element ({a1}, {a2}, {a3})";
                return p;
            }

            // -- alias des modes d'operande (opcodes E7..FF) ------------------
            // La table des opcodes commence en `cs:[0x24]` (IMG:026F2 :
            // `call word ptr cs:[bx+0x24]`, sans aucune borne) et celle des
            // modes en `cs:[0x1F2]`. Or 0x24 + 2 × 0xE7 = 0x1F2 : **les deux
            // tables se recouvrent**, et l'entrée d'un opcode k ≥ 0xE7 EST
            // celle du mode 2 × (k − 0xE7). Vérifié entrée par entrée dans
            // l'image, de `E7 -> IMG:069C7 = mode 00` à `FF -> IMG:06BF6 =
            // mode 30`.
            //
            // Autrement dit le portage PC n'a que **231 opcodes**, 0x00 à 0xE6.
            // Les noms au delà — `czoom`, `cwalkmap`, `caset`… — viennent du
            // témoin, qui couvre les jeux Silmarils plus tardifs où le jeu
            // d'opcodes s'est étendu.
            //
            // La borne partait de 0xE8 : `op_E7` retombait au repli alors qu'il
            // est l'alias du mode 00. Aucun script ne le franchit, mais s'il le
            // faisait il ne poserait pas `dx` et le branchement suivant serait
            // faux.
            case >= 0xE7:
            {
                var mode = (byte)(2 * (op - 0xE7));
                _indexStack.Clear();
                Dx = EvalMode(mode, ref p, 0);
                text = $"op_{op:X2} = mode {mode:X2} -> {Dx}";
                return p;
            }

            // -- palettes -----------------------------------------------------
            // op_BC (IMG:5C08) = FONDU : l'operande est la vitesse (pas de 63
            // niveaux DAC, compteurs ss:[0CBB..0CBE]). Il ne lit RIEN d'autre
            // dans le flux — les « 32 octets » du premier modele etaient un
            // rep movsw INTERNE (ss:1743 -> ss:0E43), pas du bytecode.
            case 0xBC:
            {
                // IMG:5C56 — le seul opérande est la durée ; la palette visée
                // devient le noir (IMG:5CE0 : `rep stosb 0` sur ss:[1443]).
                var v = Evaluate(ref p);
                _paletteCible ??= new byte[768];
                Array.Clear(_paletteCible);
                LancerFondu(v);
                text = $"op_BC vers le noir en {v} ({_fonduEtapes} etape(s) de "
                       + $"{_fonduPas}, {_fonduRecharge + 1} tic(s) chacune)";
                return p;
            }

            // op_BE (IMG:5B92) = PALETTE DEPUIS UN BLOC : (vitesse, bloc N).
            // IMG:5BBD resout le bloc via la table +0x0E ; type 0xFE = bloc
            // palette. Variante 0xFF : en-tete de 4 octets puis 768 octets RGB
            // 8 bits, dans cet ordre. La taille du bloc le prouve — celui du
            // logo occupe 0x4EC8..0x51CC, soit exactement 4 + 768 octets — et
            // le rendu le confirme : a +4 l'embleme est dore sur fond noir,
            // a +2 il etait violet sur fond jaune.
            case 0xBE:
            {
                var blkIdx = Evaluate(ref p);             // op1 -> dx (teste par jns)
                var savedDx = Dx;
                var speed = Evaluate(ref p);              // op2 -> cx (699E preserve dx)
                Cx = speed;
                Dx = savedDx;

                // IMG:5BB0 — un numéro négatif n'est pas un bloc : -1 et -2
                // désignent les deux emplacements de garde, et le gestionnaire
                // recopie l'un d'eux dans la palette visée (IMG:5BD5). Toute
                // autre valeur négative ne fait rien.
                if (blkIdx < 0)
                {
                    if (blkIdx is -1 or -2)
                    {
                        _paletteCible ??= new byte[768];
                        Array.Copy(_paletteGardee[-blkIdx - 1], _paletteCible, 768);
                        LancerFondu(speed);
                        text = $"op_BE restaure la garde {-blkIdx} (vitesse {speed})";
                    }
                    else
                    {
                        text = $"op_BE ({blkIdx}) — hors des deux gardes";
                    }

                    return p;
                }

                if (!ApplyPalette(blkIdx))
                {
                    text = $"op_BE ({blkIdx}, {speed}) — bloc {blkIdx} n'est pas une palette";
                    return p;
                }

                LancerFondu(speed);
                text = $"op_BE palette bloc {blkIdx} en {speed} "
                       + $"({_fonduEtapes} etape(s) de {_fonduPas})";
                return p;
            }

            // op_68 `cpalette` (IMG:5B6A) = LA MEME PALETTE, SANS FONDU. C'est
            // l'opcode que la presentation emploie a chaque tableau : op_BE ne
            // sert qu'aux deux fondus d'ouverture et de fermeture. Le laisser au
            // repli revenait a garder la palette du logo pour toute la suite —
            // 33 changements de couleurs perdus sur la seule introduction.
            case 0x68:
            {
                var blkIdx = Evaluate(ref p);

                // IMG:5981/5993 — le gestionnaire remet les trois compteurs de
                // fondu à zéro puis appelle `topalette` avec cx = 0 : c'est ce
                // zéro qui rend l'installation instantanée, et c'est la seule
                // chose qui sépare `cpalette` de `ctopalet`.
                if (blkIdx < 0)
                {
                    if (blkIdx is -1 or -2)
                    {
                        _paletteCible ??= new byte[768];
                        Array.Copy(_paletteGardee[-blkIdx - 1], _paletteCible, 768);
                        LancerFondu(0);
                        text = $"op_68 restaure la garde {-blkIdx}";
                    }
                    else
                    {
                        text = $"op_68 ({blkIdx}) — hors des deux gardes";
                    }

                    return p;
                }

                if (!ApplyPalette(blkIdx))
                {
                    text = $"op_68 ({blkIdx}) — pas de palette";
                    return p;
                }

                LancerFondu(0);
                text = $"op_68 palette bloc {blkIdx}";
                return p;
            }

            // op_2A `crandom` (IMG:2AFC) : l'operande devient la graine ; a
            // zero, la VM lit le mot bas du compteur de tics du BIOS, en
            // 0040:006C — soit 18,2 pas par seconde depuis minuit. C'est ce
            // qui rend une partie non reproductible ; ISHAR_SEED la fige, ce
            // qui est indispensable pour comparer deux executions pas a pas.
            case 0x2A:
            {
                var graine = Evaluate(ref p);
                _seed = graine != 0
                    ? (ushort)graine
                    : (ushort)(Environment.GetEnvironmentVariable("ISHAR_SEED") is { } g
                               && int.TryParse(g, out var fixe)
                        ? fixe
                        : Environment.TickCount64 * 182 / 10000);
                text = $"op_2A graine {_seed}";
                return p;
            }

            // op_34 `cprotect` : niveau de protection contre l'effacement.
            case 0x34:
            {
                _protect = (sbyte)Evaluate(ref p);
                text = $"op_34 protection {_protect}";
                return p;
            }

            // op_E6 (IMG:58E5) = mise en garde de la palette VISÉE, dans l'un
            // des deux emplacements. `IMG:58E8` n'accepte que -1 et -2 : le
            // test est `jns` puis `cmp dx,-2 / jl`, donc zéro ou positif ne
            // garde rien. `ctopalet` et `cpalette` les relisent.
            case 0xE6:
            {
                var v = Evaluate(ref p);
                if (v is -1 or -2 && _paletteCible is not null)
                {
                    Array.Copy(_paletteCible, _paletteGardee[-v - 1], 768);
                    text = $"op_E6 garde la palette en {-v}";
                }
                else
                {
                    text = $"op_E6 ({v}) — hors des deux gardes";
                }

                return p;
            }

            // -- affectations (IMG:2915 / 2937 / 293D / 295F) -----------------
            case 0x1E:                                    // valeur := expr
            {
                var v = Evaluate(ref p);
                var d1E = ReadDestination(ref p);
                text = $"op_1E {v} {d1E}";
                return p;
            }
            case 0x1F:                                    // evalue seulement (dx)
            {
                var debut1F = p;
                var v = Evaluate(ref p);
                text = $"op_1F ({v})";
                // ISHAR_OCTETS=1 — les octets bruts de l'expression, a cote de
                // sa valeur. Une condition qui rend le mauvais resultat ne se
                // lit pas dans son resultat : il faut voir ce qu'elle EST.
                // C'est ce qui a permis de decoder le test « la souris est-elle
                // dans la vue 3D » (`glob16[76] < 0x100`) du script de souris.
                // `ceval` est l'opcode le plus franchi du jeu — un tiers des pas.
                // Batir sa chaine d'octets a chaque passage couterait le triple
                // du temps d'execution ; on ne la batit que dans la fenetre de
                // dictee, ou quand ISHAR_OCTETS la reclame explicitement.
                if (_octetsExpression
                    || (_sacFenetre >= 0 && Tick <= _sacFenetre && Context == _derniereTachePose))
                {
                    var octets = new System.Text.StringBuilder();
                    for (var k = debut1F; k < p && k < debut1F + 48; k++)
                        octets.Append($"{Memory.ReadByte(k):X2} ");
                    text += $" [{octets.ToString().TrimEnd()}]";
                }

                return p;
            }
            case 0x20:                                    // valeur += expr
            {
                var v = Evaluate(ref p);
                var d20 = ReadDestination(ref p, add: true);
                text = $"op_20 {v} {d20}";
                return p;
            }
            case 0x21:                                    // valeur -= expr (neg puis +=)
            {
                Dx = (short)-Evaluate(ref p);
                var d21 = ReadDestination(ref p, add: true);
                text = $"op_21 {-Dx} {d21}";
                return p;
            }

            // -- divers (IMG:2E94 / 2E93) -------------------------------------
            case 0x3A:
                text = "op_3A";                           // ss:[0C37] = 0
                return p;
            case 0x3B:
                text = "op_3B";                           // ret nu
                return p;

            // -- configuration video (IMG:31ED) : ss:[1DD7..1DDD] -------------
            case 0xE0:
            {
                var a = Evaluate(ref p);
                var b = Evaluate(ref p);
                var c = Evaluate(ref p);
                var dd = Evaluate(ref p);
                text = $"op_E0 video ({a}, {b}, {c}, {dd})";
                return p;
            }
        }

        if (info.Kind == OpcodeKind.Unused)
        {
            text = "nop";
            return p;
        }

        if (info.Kind == OpcodeKind.String)
        {
            // Opcode 70 `cfopen` : deux chemins, selon le premier octet
            // (IMG:06383). À 0xFF le gestionnaire saute en IMG:06390, qui fait
            // `add si,1` puis DEUX appels au décodeur (IMG:06393, IMG:06396) —
            // ne consommer que l'octet laissait deux opérandes dans le flux, et
            // tout ce qui suit glissait. Sinon c'est la chaîne, puis un mot.
            // Opcode 70 `cfopen`, branche a 0xFF (IMG:06390) : le nom n'est pas
            // dans le flux, il est CONSTRUIT — le premier operande laisse une
            // chaine derriere lui, le second donne le mode. C'est par la que le
            // jeu lit ses tables de donnees, et ne pas l'ouvrir laissait tous
            // les `cfreadb` suivants rendre zero octet : les tableaux restaient
            // vides, et le script prenait d'autres chemins.
            if (op == 0x70 && Memory.ReadByte(p) == 0xFF)
            {
                p++;
                Evaluate(ref p);                          // laisse le nom dans LastString
                var nomConstruit = LastString;
                var mode = Evaluate(ref p);
                text = $"op_70 ouvre \"{nomConstruit}\" (mode {mode:X4}) — "
                       + (OuvrirFichier(nomConstruit, mode) ? "ouvert" : "ABSENT");
                _trace.Note(text);
                return p;
            }

            p += info.Operands;                       // octets avant la chaine
            var name = Memory.ReadCString(p);
            var adresseChaine = p;
            var octetsChaine = Memory.CStringLength(p);       // le zéro final compris
            p += octetsChaine + info.DirectBytes;

            // op_70 `cfopen` : la chaîne est un nom de fichier, suivi du mode.
            // Le jeu y lit ses tables (`TAB1.FIC`) et y écrit ses sauvegardes.
            if (op == 0x70)
            {
                // IMG:0638C — le mode est le mot qui SUIT la chaine.
                var mode70 = (short)Memory.ReadWord(adresseChaine + octetsChaine);
                text = $"op_70 ouvre \"{name}\" (mode {mode70:X4}) — "
                       + (OuvrirFichier(name, mode70) ? "ouvert" : "ABSENT");
                _trace.Note(text);
                return p;
            }

            // -- les trois ÉCRITURES de fichier -------------------------------
            // `cfcreat` (72, IMG:63AB) : `INT 21h AH=3Ch` avec un attribut nul,
            // puis fermeture aussitôt (IMG:20B5) — il crée un fichier VIDE. Le
            // mot qui suit la chaîne (`IMG:63B2 lodsw`) serait l'attribut, mais
            // `IMG:210D` fait `sub cx, cx` juste avant l'appel : c'est le
            // binaire lui-même qui le jette.
            // `cfdel` (73, IMG:63BA) : `AH=41h`.
            // `cfwritei` (76, IMG:63F8) : `AH=40h`, et `cx` compte la chaîne
            // AVEC son octet nul (IMG:63FC : `inc cx` avant chaque `lodsb`).
            //
            // La machine n'écrit que dans son répertoire de sauvegardes : les
            // données d'origine restent intactes, quel que soit le nom demandé.
            if (op is 0x72 or 0x73 or 0x76)
            {
                text = $"op_{op:X2} \"{name}\" — {EcrireFichier(op, name, adresseChaine, octetsChaine)}";
                return p;
            }

            text = $"op_{op:X2} \"{name}\"";
            return p;
        }

        if (info.Kind == OpcodeKind.AlignedTable)
        {
            // Opcode 2E (IMG:5738) : operande, octet de compte, alignement sur mot
            // pair, puis (compte + 1) entrees de 4 octets.
            var v = Evaluate(ref p);
            var count = Memory.ReadByte(p++) + 1;
            if ((p & 1) != 0)
                p++;
            p += 4 * count;
            text = $"op_{op:X2} ({v}) <table de {count}>";
            return p;
        }

        // Un opcode a consommation non tranchee sans implementation explicite
        // ci-dessus ne peut pas etre franchi sans risque de desynchronisation.
        if (info.Kind == OpcodeKind.Ambiguous)
            throw new InvalidDataException($"consommation non tranchee (IMG:{info.Handler:X4})");

        // Opcode dont la semantique n'est pas encore portee : on evalue ses
        // operandes pour de vrai — dx et cx doivent vivre, les branchements en
        // dependent — et on saute ses octets directs, dans l'ordre du gestionnaire.
        // On le note : un opcode franchi par ce repli est un opcode dont l'effet
        // est perdu, et c'est la premiere chose a regarder quand la sequence
        // se deroule sans planter mais pas comme il faut.
        _fallback.Add(op);
        var args = new List<string>();
        var shape = ShapeAudit.TryGetValue(op, out var corrige) ? corrige : info.Shape;
        if (shape.Length > 0)
        {
            foreach (var ev in shape.Split(','))
                if (ev == "o")
                    args.Add(Evaluate(ref p).ToString());
                else if (ev == "dest")
                    args.Add(ReadDestination(ref p));
                else
                    p += int.Parse(ev[1..]);
        }

        text = args.Count == 0 ? $"op_{op:X2}" : $"op_{op:X2} ({string.Join(", ", args)})";
        return p;
    }

    /// <summary>
    /// Les gabarits que le générateur rate, relevés par <c>re/audit_opcodes.py</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>gen_shapes.py</c> compte les lectures du flux et les appels au
    /// décodeur, mais il ne suit pas les <b>sauts de queue</b>. Or beaucoup de
    /// gestionnaires finissent par <c>jmp IMG:291B</c> — le lecteur d'octet de
    /// destination. Le gabarit généré perd alors cet octet (ou le compte comme
    /// un octet direct, ce qui est faux dès que la destination en consomme
    /// plusieurs), et tout ce qui suit l'opcode glisse.
    /// </para>
    /// <para>
    /// L'audit a trouvé 37 écarts sur 256. Ceux dont la sémantique est portée
    /// explicitement plus haut n'ont pas besoin d'entrée ici ; ne restent que
    /// ceux qui passent par le repli. Le jeton <c>dest</c> lit une destination.
    /// </para>
    /// <para>
    /// Une <b>famille entière</b> s'est révélée à la relecture : les opcodes
    /// d'interrogation d'entités (<c>0x53</c>–<c>0x60</c>, <c>0x8E</c>,
    /// <c>0x8F</c>, <c>0x9C</c>, <c>0xA5</c>, <c>0xCA</c>–<c>0xCC</c>,
    /// <c>0xE1</c>) partagent une même queue. Leur boucle de recherche se
    /// termine en <c>IMG:5349</c> par <c>pop si</c> puis <c>jmp 0x4BC4</c> — le
    /// lecteur de destination. Plusieurs gabarits codaient cette queue en
    /// <c>d1</c>, ce qui n'est juste que si la destination tient sur un octet ;
    /// elle peut en prendre plus, et le flux glissait alors.
    /// </para>
    /// </remarks>
    private sbyte _protect;             // op_34 `cprotect`
    private byte _qualite;              // op_D5 `cquality`
    private FileStream? _fichier;       // le fichier ouvert par op_70 `cfopen`

    /// <summary>
    /// Ouvre un fichier du jeu pour <c>cfopen</c>. Rend faux s'il manque et que
    /// le mode ne demande pas de le créer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>IMG:01F97</c> — le mot qui suit le nom n'est pas décoratif : il porte
    /// deux bits de création, lus dans cet ordre par le binaire.
    /// </para>
    /// <list type="bullet">
    /// <item><c>0x200</c> (<c>IMG:01F9A</c>) : <c>AH=4Eh</c> cherche le fichier ;
    ///       s'il MANQUE, <c>AH=3Ch</c> le crée et la routine s'arrête là.</item>
    /// <item><c>0x400</c> (<c>IMG:01FAC</c>) : même recherche ; s'il EXISTE,
    ///       <c>AH=3Ch</c> le recrée — donc le vide.</item>
    /// </list>
    /// <para>
    /// Les deux ensemble donnent « toujours un fichier neuf », et c'est ce
    /// qu'emploie la sauvegarde de partie. Sans eux il ne reste que
    /// <c>AH=3Dh AL=2</c> en <c>IMG:01FE7</c>, qui n'ouvre que l'existant :
    /// le jeu demandait le nom, écrivait ses <c>cfwritev</c>/<c>cfwriteb</c>
    /// dans le vide, et aucune partie ne s'enregistrait jamais.
    /// </para>
    /// </remarks>
    private bool OuvrirFichier(string nom, int mode)
    {
        _fichier?.Dispose();
        _fichier = null;

        var chemin = FindGameFile(nom);
        var creer = chemin is null ? (mode & 0x200) != 0 : (mode & 0x400) != 0;
        if (creer)
        {
            // On ne crée QUE dans le répertoire des sauvegardes — même règle
            // que `cfcreat` et `cfdel`. Les données d'origine ne bougent pas.
            if (CheminEcriture(nom) is not { } neuf)
                return false;

            try
            {
                File.WriteAllBytes(neuf, []);             // IMG:0210F, attribut nul
                chemin = neuf;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                        or ArgumentException)
            {
                return false;
            }
        }

        if (Environment.GetEnvironmentVariable("ISHAR_FICHIERS") == "1")
            System.Console.Error.WriteLine(
                $"FICHIER tic {Tick} : cfopen \"{nom}\" mode {mode:X4}"
                + $" -> {chemin ?? "ABSENT"}{(creer ? " [cree]" : "")}");

        if (chemin is null)
            return false;

        // Un fichier du répertoire des sauvegardes s'ouvre en LECTURE-ÉCRITURE,
        // pour que `cfwritei` puisse y écrire ; les données d'origine restent
        // en lecture seule, quoi qu'en dise le mode passé à `cfopen`.
        var inscriptible = RepertoireSauvegardes is { } rep
                           && Path.GetFullPath(chemin)
                                  .StartsWith(Path.GetFullPath(rep), StringComparison.Ordinal);

        try
        {
            _fichier = new FileStream(chemin, FileMode.Open,
                inscriptible ? FileAccess.ReadWrite : FileAccess.Read);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Exécute <c>cfcreat</c>, <c>cfdel</c> ou <c>cfwritei</c>, et rend ce qui
    /// s'est passé — pour la trace, et pour qu'un échec se voie.
    /// </summary>
    private string EcrireFichier(byte op, string nom, int adresse, int octets)
    {
        try
        {
            switch (op)
            {
                case 0x72:                                    // cfcreat
                {
                    if (CheminEcriture(nom) is not { } creer)
                        return "sans repertoire de sauvegarde";

                    _fichier?.Dispose();                      // IMG:20B5 ferme aussitot
                    _fichier = null;
                    File.WriteAllBytes(creer, []);            // IMG:210D, attribut nul
                    return $"cree ({creer})";
                }

                case 0x73:                                    // cfdel
                {
                    // On n'efface QUE dans le repertoire des sauvegardes.
                    if (CheminEcriture(nom) is not { } cible)
                        return "sans repertoire de sauvegarde";
                    if (!File.Exists(cible))
                        return "absent — rien a effacer";

                    File.Delete(cible);
                    return $"efface ({cible})";
                }

                case 0x76:                                    // cfwritei
                {
                    if (_fichier is not { CanWrite: true })
                        return "aucun fichier ouvert en ecriture";

                    _fichier.Write(Memory.Slice(adresse, octets));
                    _fichier.Flush();
                    return $"{octets} octet(s) ecrit(s)";
                }

                default:
                    throw new InvalidDataException($"EcrireFichier : op_{op:X2} inattendu");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                    or ArgumentException or NotSupportedException)
        {
            return $"ECHEC : {e.Message}";
        }
    }

    private readonly HashSet<byte> _fallback = [];

    /// <summary>
    /// Les opcodes franchis par le repli générique : leur flux est consommé
    /// correctement, mais leur effet est perdu.
    /// </summary>
    public IReadOnlySet<byte> FallbackOpcodes => _fallback;

    private static readonly Dictionary<byte, string> ShapeAudit = new()
    {
        [0x3C] = "o,d2,dest",              // IMG:2CCE — comme op_40, avec un préfixe
        [0x53] = "o,o,o,o,dest",           // IMG:4A15
        [0x54] = "o,o,o,o,dest",           // IMG:4AE1
        [0x55] = "o,o,o,o,o,dest",         // IMG:4B17
        [0x56] = "o,o,o,o,o,dest",         // IMG:4B59
        [0x58] = "dest",                   // IMG:4BA4 — dépile la table de requête
        [0x59] = "o,o,dest",               // IMG:551A
        [0x5B] = "o,o,dest",               // IMG:5274
        [0x5C] = "o,o,o,dest",             // IMG:55DC
        [0x5D] = "o,o,d2,dest",            // IMG:5594
        [0x5E] = "o,o,o,dest",             // IMG:556B
        [0x60] = "dest",                   // IMG:4BC4
        [0x74] = "dest",                   // IMG:63C5 — lit deux octets d'un fichier
        [0x8E] = "o,dest",                 // IMG:4A57
        [0x8F] = "o,o,dest",               // IMG:4A9C
        [0x93] = "o,dest",                 // IMG:50BD
        [0xA2] = "o",                      // IMG:3BCE — IMG:48CC, un seul opérande
        [0xA3] = "o,o,dest",               // IMG:4967
        [0xA4] = "o,o,o,dest",             // IMG:49A2
        [0xA5] = "o,o,dest",               // IMG:49DD
        [0xAF] = "dest,dest,dest",         // IMG:2CBC — trois valeurs rangées
        [0xB0] = "dest",                   // IMG:29C4 — saisie de texte
        [0xB1] = "dest",                   // IMG:29B5
        [0x9C] = "dest",                   // IMG:51AF — ne lit rien avant
        [0xCA] = "o,dest",                 // IMG:515F
        [0xCB] = "o,d2,dest",              // IMG:543B
        [0xCC] = "o,o,d2,dest",            // IMG:55B8
        [0xE1] = "dest",                   // IMG:4BCD
    };

    /// <summary>Levée par l'opcode <c>3F</c> : la tâche s'endort (reprise sur réveil).</summary>
    public sealed class TaskYield : Exception;

    /// <summary>
    /// Levée par <c>op_11</c> hors du fil principal (<c>IMG:0281B</c>) : le
    /// corps du gestionnaire est fini.
    /// </summary>
    /// <remarks>
    /// C'est le même <c>add sp, 2 / ret</c> que <c>op_42</c> dans l'original,
    /// mais surtout pas <see cref="TickYield"/> ici : <c>_tickYield</c> remonte
    /// en <c>again</c>, et la boucle <c>--boot</c> s'arrête quand aucune tâche
    /// n'a cédé le tic. Un gestionnaire qui se termine normalement à chaque tic
    /// rendrait <c>again</c> toujours vrai et masquerait tous les arrêts.
    /// </remarks>
    public sealed class FinDeCorps(int position) : Exception
    {
        public int Position { get; } = position;
    }

    /// <summary>Levée par l'opcode <c>42</c> : la tâche cède le tic (reprise au même endroit).</summary>
    /// <summary>
    /// Levée par <c>op_42</c> (et par <c>op_3F</c> dans un fil principal) :
    /// la phase abandonne le tic. <see cref="Position"/> porte le point où elle
    /// reprendra — l'ordonnanceur ne le range en <c>bp-8</c> que pour le fil
    /// principal (<c>IMG:26B2</c>), jamais pour les gestionnaires.
    /// </summary>
    public sealed class TickYield(int position) : Exception
    {
        public int Position { get; } = position;
    }

    /// <summary>
    /// Vrai pendant le fil principal d'une tâche — <c>ss:[0C19]</c>, mis à zéro
    /// avant chaque gestionnaire de tic et incrémenté avant le fil principal
    /// (<c>IMG:2655</c>, <c>IMG:26AA</c>, <c>IMG:26C1</c>). <c>op_3F</c> en
    /// dépend : il ne cède le tic que là.
    /// </summary>
    public bool InMainThread { get; private set; }

    /// <summary>Numéro du tic d'ordonnanceur en cours, depuis le démarrage.</summary>
    public int Tick { get; private set; }

    /// <summary>
    /// Fréquence de l'horloge que le jeu se programme : <b>une interruption par
    /// trame vidéo</b>, soit 70,5 Hz sur les 70 Hz du mode 13h.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>IMG:0C51</c> se cale sur un début de balayage vertical (port
    /// <c>0x3DA</c>, bit 3), programme le canal 0 du PIT en <b>mode 3</b> avec
    /// le diviseur <c>0xFFFF</c>, laisse passer exactement une trame, puis
    /// verrouille et lit le compteur.
    /// </para>
    /// <para>
    /// En mode 3 le compteur décroît de <b>deux</b> par top d'horloge : la
    /// lecture vaut donc le double du nombre de tops écoulés. Le
    /// <c>shr ax,1</c> de <c>IMG:0C88</c> <b>convertit la lecture en tops</b> —
    /// il ne divise pas la période, comme le dossier l'avait d'abord lu. Le
    /// diviseur finalement programmé (<c>IMG:0CD6</c>) est donc le nombre de
    /// tops d'une trame, moins 100 de marge : 1 193 182 / (17 024 − 100) =
    /// <b>70,5 Hz</b>.
    /// </para>
    /// <para>
    /// C'est la même conception que sur Atari ST, où l'unité est le retour de
    /// balayage à 50 Hz : <c>ctiming</c> (<c>op_6A</c>) ne compte pas des
    /// millisecondes mais des <b>trames par tic de jeu</b>. Compter 140 Hz
    /// faisait défiler l'introduction deux fois trop vite.
    /// </para>
    /// </remarks>
    public const double TimerHz = 70.5;

    /// <summary>
    /// <c>ss:[0C99]</c> — combien de tops d'horloge dure un tic, posé par
    /// <c>op_6A</c>. Zéro veut dire « ne pas attendre » : la barrière de fin de
    /// tic (<c>IMG:3D64</c>) passe alors sans boucler. Les scripts s'en servent
    /// pour ralentir une scène — l'introduction demande 5, l'écran-titre 1.
    /// </summary>
    public byte TickDivider { get; private set; }

    /// <summary>Temps de jeu écoulé, en secondes, cumulé tic par tic.</summary>
    public double GameSeconds { get; private set; }

    /// <summary>
    /// Un tic d'ordonnanceur (<c>IMG:02632</c>) : parcourt la chaîne des objets
    /// (liens <c>+4</c> de la table) et donne à chaque tâche <b>trois</b>
    /// tours de parole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Le bloc de script d'une tâche porte deux gestionnaires de tic, aux mots
    /// <c>+0x0A</c> et <c>+6</c> de sa charge utile — des déplacements relatifs
    /// à leur propre mot. Ils encadrent le fil principal :
    /// </para>
    /// <list type="number">
    ///   <item><description><b>Avant</b> (<c>IMG:2667</c>) — si <c>bp-0x24</c>
    ///   est négatif et son bit 1 clair, et si le mot <c>+0x0A</c> n'est pas
    ///   nul. Il tourne même quand la tâche dort et quel que soit son
    ///   compteur de période.</description></item>
    ///   <item><description><b>Le fil principal</b> (<c>IMG:26A3</c>), repris à
    ///   <c>bp-8</c> et sauvé là — le seul des trois dont le point d'arrêt est
    ///   conservé d'un tic à l'autre.</description></item>
    ///   <item><description><b>Après</b> (<c>IMG:26B6</c>) — si le mot <c>+6</c>
    ///   n'est pas nul.</description></item>
    /// </list>
    /// <para>
    /// Entre le premier et le second, <c>IMG:269D</c> décrémente <c>bp-1</c> :
    /// la tâche ne fait tourner son fil principal qu'un tic sur <c>bp-2</c>,
    /// rechargé en <c>IMG:26E0</c>. N'exécuter que le fil principal, à chaque
    /// tic, laissait l'introduction sans ses superviseurs et lui donnait un
    /// rythme faux.
    /// </para>
    /// </remarks>
    /// <returns>Instructions franchies, et vrai si au moins une tâche a cédé le tic.</returns>
    public (int Steps, bool Again) RunTick(int maxSteps)
    {
        // La barriere de fin de tic attend TickDivider tops d'horloge ; un
        // diviseur nul n'attend pas, et vaut alors un top. Cumuler donne le
        // temps de jeu ecoule, seule mesure comparable a l'original.
        Tick++;
        LibererQuarantaine();
        GameSeconds += Math.Max((byte)1, TickDivider) / TimerHz;
        _trace.Tick = Tick;
        _trace.Seconds = GameSeconds;
        var total = 0;
        var again = false;
        var entry = 0;
        var guard = 0;
        while (guard++ < 256)
        {
            Etape = $"tache {entry}";
            _taskIndex = entry;                           // ss:[0B02] (IMG:02640)
            _queryAll = false;                            // ss:[0C96] (IMG:0264F)
            var ctx = Memory.ReadWord(Layout.ObjectTableOffset + entry);
            if (ctx != 0)
            {
                var av = total;
                total += RunTask(entry, ctx, maxSteps, ref again);
                if (_espionTaches)
                    System.Console.Error.WriteLine(
                        $"TACHE tic {Tick} entree {entry} ctx {ctx:X5} : {total - av} pas");
            }

            if (Finished)
                break;

            // IMG:0263C — le maillon suivant est relu ICI, au sommet du tour,
            // donc APRES l'execution de la tache. C'est ce qui permet a une
            // tache creee par `clive` de tourner des le tic ou elle nait :
            // `clive` l'insere juste derriere sa creatrice, et la chaine passe
            // dessus aussitot. Le lire avant l'execution la rendait invisible —
            // LOGO.IO naissait a chaque tic sans jamais etre ordonnancee.
            entry = Memory.ReadWord(Layout.ObjectTableOffset + entry + 4);
            if (entry == 0)
                break;
        }

        Etape = "UpdateRecords";
        UpdateRecords();
        Etape = "AvancerFondu";
        AvancerFondu();                                   // IMG:F818
        Etape = "tic fini";
        return (total, again);
    }

    /// <summary>
    /// <c>IMG:5BBD</c> — installe la palette du bloc <paramref name="blkIdx"/> du
    /// script courant. Rend <c>false</c> si le bloc n'est pas de type <c>0xFE</c>.
    /// </summary>
    /// <remarks>
    /// Partagée par <c>op_68</c> (<c>cpalette</c>, instantané) et <c>op_BE</c>
    /// (<c>ctopalet</c>, avec durée) : dans la VM d'origine les deux passent par
    /// <c>topalette</c>, seule la durée du fondu les sépare — un <c>cx</c> nul
    /// contre la durée demandée. Elle remplit la palette <b>visée</b> ; c'est
    /// <see cref="LancerFondu"/> qui décide comment la vivante la rejoint.
    /// </remarks>
    /// <summary>
    /// <c>IMG:39F5</c> — l'adresse du bloc numéro <paramref name="index"/>, pris
    /// dans la table du script courant ou dans celle de la racine.
    /// </summary>
    /// <remarks>
    /// <c>ss:[0C15]</c> choisit la table : les opcodes en <c>m</c> — <c>cmsound</c>,
    /// <c>cminstru</c>, <c>cmforme</c> — le mettent à 1 pour aller chercher dans
    /// la racine, les autres à 0. Le déplacement de l'entrée tient sur 32 bits,
    /// d'où <see cref="BlockOf"/>.
    /// </remarks>
    private int? ResolveBlock(int index, bool racine)
    {
        var ctx = racine ? _rootContext : Context;
        var blk = Memory.ReadFarPointer(ctx + FieldScriptBlock);
        if (blk == 0 || index < 0)
            return null;

        var t = blk + Memory.ReadWord(blk + 0x0E);
        var t2 = t + Memory.ReadWord(t);
        return BlockOf(t2 + 4 * index);
    }

    private bool ApplyPalette(short blkIdx)
    {
        if (blkIdx < 0)
            return true;                                  // IMG:5BD5 — restauration

        if (ResolveBlock(blkIdx, false) is not { } palBlk)
            return false;

        if (Memory.ReadByte(palBlk) != 0xFE)
            return false;

        var nombre = Memory.ReadByte(palBlk + 1) + 1;     // IMG:5A51 : cl = [+1] ; inc cx
        var depart = Memory.ReadByte(palBlk + 2);         // IMG:5A63 : di = 1443 + 3*[+2]
        _paletteCible ??= new byte[768];

        if (nombre == 1)
        {
            // IMG:5B1A — le cas `cx == 1` n'est pas « une couleur » : c'est le
            // bloc de SEIZE couleurs au format Atari ST, trois bits par
            // composante, deux octets chacune, et qui commence en [+2] (le
            // `sub si,2` de IMG:5B1D revient sur l'en-tete de quatre octets).
            // Le pilote EGA lit exactement le meme bloc en `rep movsw` de 16
            // mots (IMG:59C9) — c'est la palette commune aux deux pilotes.
            for (var i = 0; i < 16 && depart + i < 256; i++)
            {
                var b0 = Memory.ReadByte(palBlk + 2 + i * 2);
                var b1 = Memory.ReadByte(palBlk + 3 + i * 2);
                var k = (depart + i) * 3;
                _paletteCible[k + 0] = Etendre(b0 << 3);
                _paletteCible[k + 1] = Etendre((b1 & 0xF0) >> 1);
                _paletteCible[k + 2] = Etendre((b1 & 0x0F) << 3);
            }
        }
        else
        {
            // IMG:5A81 — `nombre` couleurs sur huit bits depuis [+4], que le
            // DAC ne prend que sur six : deux `shr al,1`.
            for (var i = 0; i < nombre && depart + i < 256; i++)
            for (var c = 0; c < 3; c++)
                _paletteCible[(depart + i) * 3 + c] =
                    (byte)(Memory.ReadByte(palBlk + PaletteHeader + i * 3 + c) >> 2);
        }

        return true;
    }

    /// <summary>
    /// <c>IMG:59F2</c>..<c>IMG:5A3E</c> — règle la cadence d'un fondu, puis le
    /// lance ou installe la palette d'un coup.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La durée demandée n'est ni un nombre d'étapes ni un nombre de tics :
    /// c'est l'un OU l'autre, selon qu'elle est plus courte ou plus longue que
    /// les <b>63 niveaux</b> du convertisseur.
    /// </para>
    /// <list type="bullet">
    /// <item>durée nulle — aucun fondu, la palette visée devient la vivante ;</item>
    /// <item>durée &lt; 63 — une étape par tic, et l'on avance de
    /// <c>63 / durée + 1</c> niveaux à chaque fois (<c>IMG:5A08</c>) ;</item>
    /// <item>durée ≥ 63 — un niveau par étape, et l'étape dure
    /// <c>durée / 63 + 1</c> tics (<c>IMG:5A27</c>).</item>
    /// </list>
    /// <para>
    /// Le fondu part immédiatement d'un premier pas (<c>IMG:5AF3</c>) : il ne
    /// commence pas au tic suivant.
    /// </para>
    /// </remarks>
    private void LancerFondu(short duree)
    {
        _palette ??= new byte[768];
        _paletteCible ??= new byte[768];

        _fonduPas = 1;                                    // IMG:59F8
        if (duree != 0)
        {
            if (duree < 0x3F)                             // IMG:5A03
            {
                _fonduPas = (byte)(0x3F / duree + 1);
                _fonduEtapes = (byte)duree;
                _fonduRecharge = _fonduRestant = 1;
            }
            else                                          // IMG:5A27
            {
                _fonduEtapes = 0x3F;
                _fonduRecharge = _fonduRestant = (sbyte)(duree / 0x3F + 1);
            }
        }

        if (duree == 0)                                   // IMG:5AB2
        {
            _fonduRestant = _fonduRecharge = 0;
            _fonduEtapes = 0;
            Array.Copy(_paletteCible, _palette, 768);      // IMG:5AC9
            PaletteSale = true;
            return;
        }

        PasDeFondu();                                     // IMG:5AF3
        PaletteSale = true;
    }

    /// <summary>
    /// <c>IMG:F839</c> — une étape de fondu : chaque composante de la palette
    /// vivante avance de <see cref="_fonduPas"/> vers celle qu'elle vise, sans
    /// la dépasser.
    /// </summary>
    /// <remarks>
    /// Le drapeau <see cref="PaletteSale"/> ressort vrai tant qu'au moins une
    /// composante n'est pas arrivée : c'est ainsi que l'original sait quand
    /// s'arrêter, sans compter les étapes.
    /// </remarks>
    private void PasDeFondu()
    {
        if (_palette is null || _paletteCible is null)
            return;

        PaletteSale = false;
        for (var k = 0; k < 768; k++)
        {
            int vise = _paletteCible[k], vive = _palette[k];
            if (vise == vive)
                continue;

            PaletteSale = true;
            var v = vise < vive ? vive - _fonduPas : vive + _fonduPas;
            _palette[k] = (byte)(vise < vive ? Math.Max(v, vise) : Math.Min(v, vise));
        }
    }

    /// <summary>
    /// <c>IMG:F818</c> — le battement du fondu, un par tic d'horloge.
    /// </summary>
    /// <remarks>
    /// Le décompte descend jusqu'à devenir <b>négatif</b> — <c>dec</c> puis
    /// <c>jns</c> — et c'est alors seulement qu'une étape passe. Une recharge
    /// de <c>n</c> donne donc une étape tous les <c>n + 1</c> tics.
    /// </remarks>
    private void AvancerFondu()
    {
        if (--_fonduRestant >= 0)
            return;

        _fonduRestant = _fonduRecharge;
        PasDeFondu();
    }

    /// <summary>
    /// <c>IMG:5B27</c> — une composante nulle le reste, toute autre est étendue
    /// vers le bas par <c>or al,7</c> : le blanc plein vaut 63 et non 56.
    /// </summary>
    private static byte Etendre(int v)
    {
        v &= 0xFF;
        return (byte)(v == 0 ? 0 : v | 7);
    }

    /// <summary>
    /// <c>IMG:45DC</c>..<c>IMG:45F7</c> — le bloc que désigne une entrée de
    /// table. Le déplacement tient sur <b>32 bits</b> : <c>cx = [bx]</c> en
    /// poids faible, <c>ax = [bx+2]</c> en poids fort, l'addition 16 bits
    /// reportant sa retenue dans <c>ax</c> (<c>jae / inc ax</c>), puis
    /// <c>xchg al,ah / shl ax,4</c> fait du poids fort un incrément de segment.
    /// </summary>
    /// <remarks>
    /// Ne lire que le mot bas plafonne une ressource à 64 ko de son entrée.
    /// <c>presen.IO</c> en fait 143 : son décor et ses battants de porte y
    /// étaient hors de portée, et ne s'affichaient pas.
    /// </remarks>
    private int BlockOf(int entryAddr) =>
        entryAddr + Memory.ReadWord(entryAddr) + Memory.ReadWord(entryAddr + 2) * 0x10000;

    /// <summary>
    /// <c>IMG:580D</c>..<c>IMG:5846</c> — dépose des mots dans l'anneau de
    /// messages d'une tâche. La tête d'écriture est <c>bp-0x1C</c>, la tête de
    /// lecture <c>bp-0x1E</c> ; l'anneau fait <c>bloc[+0x16]</c> octets et se
    /// referme dès que la tête d'écriture atteint <c>-0x34</c>. Si elle
    /// rattrape la tête de lecture, l'anneau est plein et le reste du message
    /// est perdu — le code d'origine s'arrête là aussi.
    /// </summary>
    /// <returns>Le nombre de mots effectivement déposés.</returns>
    private int PostMessage(int tctx, int count, ref int p)
    {
        var taille = (short)Memory.ReadWord(
            Memory.ReadFarPointer(tctx + FieldScriptBlock) + 0x16);
        var ecriture = (short)Memory.ReadWord(tctx - 0x1C);
        var lecture = (short)Memory.ReadWord(tctx - 0x1E);
        var poses = 0;

        for (var k = 0; k < count; k++)
        {
            var v = Evaluate(ref p);
            var place = ecriture;

            ecriture += 2;                                // IMG:581F
            if (ecriture >= -0x34)                        // IMG:5822
                ecriture -= taille;

            if (ecriture == lecture)                      // IMG:5829 — plein
            {
                Memory.WriteWord(tctx - 0x1C, (ushort)ecriture);
                for (var reste = k + 1; reste < count; reste++)
                    Evaluate(ref p);                      // IMG:5851 — on consomme
                return poses;
            }

            Memory.WriteWord(tctx + place, (ushort)v);    // IMG:583C
            poses++;
        }

        Memory.WriteWord(tctx - 0x1C, (ushort)ecriture);  // IMG:5842
        Memory.WriteByte(tctx - 0x24,
            (byte)(Memory.ReadByte(tctx - 0x24) | 0x80)); // IMG:5846 — arme
        return poses;
    }

    /// <summary>
    /// <c>IMG:3C76</c> — retient la position d'une tâche avant de l'exécuter.
    /// </summary>
    private long _entitesSuivies;

    /// <summary>Combien d'entités ont suivi le déplacement de leur tâche.</summary>
    public long EntitesSuivies => _entitesSuivies;

    private (short X, short Y, short Z) SauverPosition(int ctx) =>
        ((short)Memory.ReadWord(ctx),
         (short)Memory.ReadWord(ctx + 2),
         (short)Memory.ReadWord(ctx + 4));

    /// <summary>
    /// <c>IMG:3C97</c> — une tâche qui a bougé emmène ses entités avec elle.
    /// </summary>
    /// <remarks>
    /// <para>
    /// L'enregistrement porte une COPIE de la position de sa tâche, prise à sa
    /// naissance (<c>IMG:3554</c>) ; la projection du tracé la lit telle quelle
    /// (<c>IMG:36E1</c>). Rien, donc, ne ferait suivre une entité si l'original
    /// ne translatait pas explicitement la chaîne de la tâche du déplacement
    /// qu'elle vient de faire — et c'est exactement ce que fait cette routine,
    /// appelée après chacune des deux phases de <c>IMG:2655</c>.
    /// </para>
    /// <para>
    /// Sans elle, un objet qu'on ramasse reste où le clic l'a laissé pendant que
    /// sa tâche suit fidèlement la souris : c'est le sac qui ne bouge plus.
    /// Les monstres, eux, ne le montraient pas — ils REPOSENT leurs couches à
    /// chaque tic, ce qui recalcule la copie et masquait le manque.
    /// </para>
    /// <para>
    /// L'état passe à <c>2</c> (« déplacé ») s'il valait <c>0</c> ; un état déjà
    /// posé — <c>0xFF</c> pour un neuf — n'est pas écrasé (<c>IMG:3CD2</c>).
    /// </para>
    /// </remarks>
    private void TranslaterEnregistrements(int ctx, (short X, short Y, short Z) avant)
    {
        var dx = (short)(Memory.ReadWord(ctx) - avant.X);
        var dy = (short)(Memory.ReadWord(ctx + 2) - avant.Y);
        var dz = (short)(Memory.ReadWord(ctx + 4) - avant.Z);
        if (dx == 0 && dy == 0 && dz == 0)                // IMG:3CB5..3CBF
            return;

        var garde = 0;
        for (var rec = Memory.ReadWord(ctx - 0x18); rec != 0 && garde++ < 600;
             rec = Memory.ReadWord(rec + 4))
        {
            if (!MaillonValide(rec))
                break;

            _entitesSuivies++;
            if (Memory.ReadByte(rec) == 0)                // IMG:3CCF
                Memory.WriteByte(rec, 2);

            Memory.WriteWord(rec + 0x16, (ushort)(Memory.ReadWord(rec + 0x16) + dx));
            Memory.WriteWord(rec + 0x18, (ushort)(Memory.ReadWord(rec + 0x18) + dy));
            Memory.WriteWord(rec + 0x1A, (ushort)(Memory.ReadWord(rec + 0x1A) + dz));
        }
    }

    /// <summary>Les trois phases d'une tâche, dans l'ordre de <c>IMG:2655</c>.</summary>
    private int RunTask(int entry, int ctx, int maxSteps, ref bool again)
    {
        var total = 0;

        // La tache peut se terminer d'elle-meme (op_44) au milieu de ses
        // phases : son entree est alors rendue et son contexte n'est plus a
        // parcourir. On le verifie avant chaque phase suivante.
        bool Vivante() => Memory.ReadWord(Layout.ObjectTableOffset + entry) == ctx;

        // IMG:265B — le gestionnaire « avant », hors sommeil et hors periode.
        var drapeaux = (sbyte)Memory.ReadByte(ctx - 0x24);
        if (drapeaux < 0 && (drapeaux & 2) == 0)
        {
            var avant0A = SauverPosition(ctx);            // IMG:0267D
            total += RunHandler(ctx, 0x0A, maxSteps, ref again);
            if (!Vivante())
                return total;

            TranslaterEnregistrements(ctx, avant0A);      // IMG:0268B
        }

        // IMG:268E — endormie : rien de plus. Le 0xFF de la creation devient 1.
        var eveil = (sbyte)Memory.ReadByte(ctx - 4);
        if (eveil == 0)
        {
            if (_espionTaches)
                System.Console.Error.WriteLine($"  ctx {ctx:X5} DORT (bp-4 = 0)");
            return total;
        }
        if (eveil < 0)
            Memory.WriteByte(ctx - 4, 1);

        // IMG:269D — le compteur de periode : un tic sur bp-2.
        var periode = (byte)(Memory.ReadByte(ctx - 1) - 1);
        Memory.WriteByte(ctx - 1, periode);
        if (periode != 0)
        {
            if (_espionTaches)
                System.Console.Error.WriteLine(
                    $"  ctx {ctx:X5} ATTEND : periode {periode} (recharge bp-2 = "
                    + $"{Memory.ReadByte(ctx - 2)})");
            return total;
        }

        // IMG:26A3 — le fil principal, seul a garder son point d'arret.
        var avantFil = SauverPosition(ctx);               // IMG:026A3
        Context = ctx;
        Pc = Memory.ReadFarPointer(ctx - 8);
        InMainThread = true;
        total += Run(maxSteps);
        InMainThread = false;
        again |= _tickYield;

        if (!Vivante())
            return total;

        Memory.WriteWord(ctx - 8,                               // IMG:26B2
            (ushort)(Pc - Memory.ReadWord(ctx - 6) * MainImage.Paragraph));

        total += RunHandler(ctx, 6, maxSteps, ref again);       // IMG:26B6

        if (Vivante())
            TranslaterEnregistrements(ctx, avantFil);           // IMG:026DD

        if (Vivante())
            Memory.WriteByte(ctx - 1, Memory.ReadByte(ctx - 2));   // IMG:26E0
        return total;
    }

    /// <summary>
    /// Un gestionnaire de tic : le mot en <paramref name="champ"/> du bloc de
    /// script donne un déplacement relatif à lui-même. Son point d'arrêt n'est
    /// pas conservé — il repart de son début à chaque tic.
    /// </summary>
    /// <remarks>
    /// Son pointeur de pile n'est <b>pas</b> « rendu tel qu'il était » :
    /// <c>IMG:02675</c>/<c>02683</c> le font <b>transiter</b> par
    /// <c>ss:[0C56]</c>, que les opcodes <c>30</c>–<c>33</c> modifient pendant
    /// le corps. La sortie recopie la valeur COURANTE du global, pas une
    /// sauvegarde — voir <see cref="_pileGestionnaire"/>.
    /// </remarks>
    private int RunHandler(int ctx, int champ, int maxSteps, ref bool again)
    {
        var bloc = Memory.ReadFarPointer(ctx + FieldScriptBlock);
        var rel = Memory.ReadWord(bloc + champ);
        if (rel == 0)
            return 0;

        Context = ctx;
        Pc = bloc + champ + rel;
        InMainThread = false;                                   // IMG:2655 / 26C1

        _pileGestionnaire = StackPointer;                       // IMG:02679 / 026CE
        var steps = Run(maxSteps);
        StackPointer = _pileGestionnaire;                       // IMG:02683 / 026D9

        again |= _tickYield;
        return steps;
    }

    /// <summary>
    /// <c>IMG:3E55</c> — la passe de mise à jour, entre les tâches et le tracé :
    /// elle place chaque enregistrement (état <c>0xFF</c> neuf, <c>2</c> déplacé)
    /// et le laisse à l'état <b><c>0</c></b>, « posé » (<c>IMG:4210</c>).
    /// </summary>
    /// <remarks>
    /// Le placement lui-même n'est pas porté ici : la projection se fait au
    /// tracé (<see cref="DisplayList"/>), qui lit les mêmes champs. Ne reste que
    /// l'état — dont dépend le recyclage des enregistrements (<c>IMG:34D7</c>) :
    /// un enregistrement posé est réutilisable au tic suivant, un enregistrement
    /// déjà réclamé pendant ce tic ne l'est pas.
    /// </remarks>
    private void UpdateRecords()
    {
        VerifierListeLibre();

        if (TriALInsertion)
            PlacerEnregistrements();                      // IMG:3F3A

        var entry = 0;
        var guard = 0;
        while (guard++ < 64)
        {
            var ctx = Memory.ReadWord(Layout.ObjectTableOffset + entry);
            if (ctx != 0)
            {
                var inner = 0;
                for (var rec = Memory.ReadWord(ctx - 0x18); rec != 0 && inner++ < 600;
                     rec = Memory.ReadWord(rec + 4))
                {
                    if (!MaillonValide(rec))
                        break;

                    Memory.WriteByte(rec, 0);
                }
            }

            entry = Memory.ReadWord(Layout.ObjectTableOffset + entry + 4);
            if (entry == 0)
                break;
        }
    }

    private int _chainesDecrites;

    /// <summary>
    /// Décrit une chaîne d'affichage abîmée — une fois, puis se tait.
    /// </summary>
    /// <remarks>
    /// Compter une anomalie dit qu'elle existe ; la décrire dit ce qu'elle est.
    /// Sans la forme de la chaîne on ne peut que supposer par où la boucle
    /// passe.
    /// </remarks>
    private void DecrireChaine(string quoi, int element, int rec)
    {
        if (_chainesDecrites++ > 0)
            return;

        var sb = new System.Text.StringBuilder();
        sb.Append($"CHAINE ABIMEE ({quoi}) tic {Tick}, element {element:X}, enr {rec:X5}");
        var node = Memory.ReadWord(_rootContext + element + 2);
        sb.Append($", noeud {node:X5} :");
        var vus = new HashSet<int>();
        var q = node;
        var longueur = 0;
        for (; q != 0 && longueur < 4000; longueur++)
        {
            if (longueur < 8)
                sb.Append($" {q:X5}{(longueur > 0 && !DansLeReservoir(q) ? "!" : "")}");
            if (longueur > 0 && !DansLeReservoir(q))
            {
                sb.Append($" <-- {q:X5} HORS RESERVOIR [{_recordsDebut:X5}..{_recordsFin:X5}]");
                break;
            }
            if (!vus.Add(q))
            {
                sb.Append($" … <-- {q:X5} REVU au rang {longueur}");
                break;
            }

            q = Memory.ReadWord(q + 6);
        }

        sb.Append($" (longueur {longueur}, {vus.Count} distincts)");

        System.Console.Error.WriteLine(sb.ToString());
    }

    /// <summary>
    /// Retire un enregistrement de la chaîne <c>+6</c> de son élément.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ce parcours était écrit DEUX FOIS, et les deux fois <b>sans garde</b>.
    /// Une chaîne bouclée y tournait indéfiniment — et c'est exactement le gel
    /// observé en jouant : <c>op_DC ccancall</c>, au tic 6 451, ne rendait
    /// jamais la main. Le compteur de pas ne bougeait pas non plus, puisqu'il
    /// ne s'incrémente qu'APRÈS le retour du gestionnaire : un opcode qui
    /// boucle est invisible à toute garde posée dans la boucle d'exécution.
    /// </para>
    /// <para>
    /// La borne ne répare rien : elle transforme un gel en anomalie comptée.
    /// C'est le même parti que le second interprète a pris de son côté.
    /// </para>
    /// </remarks>
    private void DecrocherDeLElement(int element, int rec)
    {
        var node = Memory.ReadWord(_rootContext + element + 2);
        if (node == 0)
            return;

        var garde = 0;
        for (var q = node; q != 0; q = Memory.ReadWord(q + 6))
        {
            if (garde++ >= 600)
            {
                ChainesCassees++;
                DecrireChaine("decrochage sans fin", element, rec);
                return;
            }

            if (Memory.ReadWord(q + 6) == rec)
            {
                Memory.WriteWord(q + 6, Memory.ReadWord(rec + 6));
                return;
            }
        }
    }

    /// <summary>
    /// <c>IMG:3F3A</c> — la passe qui RANGE la chaîne d'affichage de chaque
    /// élément, au lieu de la trier au tracé.
    /// </summary>
    /// <remarks>
    /// <para>
    /// C'est un automate sur l'octet d'état de l'enregistrement, <c>[rec]</c> :
    /// à <b>0</b> il est déjà placé et la passe l'ignore (<c>IMG:3F45</c>) ; à
    /// <b>1</b> il est mort et rendu à la liste libre (<c>IMG:4002</c>) ;
    /// autrement — <c>0xFF</c>, ce que <c>IMG:3657</c> pose à la naissance — il
    /// est projeté, décroché, puis réinséré à sa place (<c>IMG:3FC7</c>), et
    /// son état retombe à zéro (<c>IMG:42BA</c>).
    /// </para>
    /// <para>
    /// Un enregistrement n'est donc rangé qu'UNE FOIS, au tic de sa naissance.
    /// Le tri au tracé, qu'on faisait jusqu'ici, ne pouvait pas rendre la règle
    /// d'égalité de <c>IMG:42AD</c> : à trois clés égales, un enregistrement
    /// NEUF passe devant les autres, un enregistrement d'un autre état passe
    /// derrière. Le compteur <see cref="ExAequoTri"/> disait 249 396 égalités
    /// en 3 200 images — la règle n'a rien d'anecdotique.
    /// </para>
    /// </remarks>
    private void PlacerEnregistrements()
    {
        foreach (var id in ElementIds)
        {
            Etape = $"PlacerEnregistrements element {id:X}";
            var elem = _rootContext + id;
            var node = Memory.ReadWord(elem + 2);
            if (node == 0)
                continue;

            var prec = node;                              // le nœud porte la tête en +6
            var garde = 0;
            while (garde++ < 600)
            {
                var rec = Memory.ReadWord(prec + 6);
                if (rec == 0)
                    break;

                // Le second interprète a la même chaîne, et il l'a trouvée
                // CASSÉE assez souvent pour y mettre un contrôle permanent
                // (`image.c`, « ERROR: infinite loop »). Un maillon qui se
                // pointe lui-même, ou deux qui se pointent l'un l'autre, font
                // tourner la passe jusqu'à la garde et rangent n'importe où.
                // On le compte plutôt que de le réparer en silence.
                if (rec == prec || Memory.ReadWord(rec + 6) == prec)
                {
                    ChainesCassees++;
                    DecrireChaine("boucle courte", id, rec);
                    break;
                }

                var etat = Memory.ReadByte(rec);
                if (etat is 0 or 1)                       // IMG:3F45 / IMG:3F49
                {
                    prec = rec;                           // la libération est ailleurs
                    continue;
                }

                // IMG:3FC7 — projeter, décrocher, ranger, éteindre l'état.
                Memory.WriteWord(rec + 0x10, (ushort)Projeter(elem, rec).Depth);
                Memory.WriteWord(prec + 6, Memory.ReadWord(rec + 6));   // IMG:3FCA

                // Un enregistrement décroché ne doit plus être joignable. S'il
                // l'est, c'est qu'il figurait DEUX FOIS dans la chaîne — et le
                // réinsérer boucle. Le contrôle s'éteint après le premier cas.
                if (_chainesDecrites == 0)
                {
                    var g2 = 0;
                    for (var q = node; q != 0 && g2++ < 700; q = Memory.ReadWord(q + 6))
                        if (Memory.ReadWord(q + 6) == rec)
                        {
                            DecrireChaine($"enr {rec:X5} encore joignable apres decrochage",
                                id, rec);
                            break;
                        }
                }

                InsererTrie(node, rec);                                 // IMG:4278
                Memory.WriteByte(rec, 0);                               // IMG:42BA
                // IMG:3FFD repart du précédent : l'enregistrement rangé porte
                // désormais l'état 0 et serait de toute façon sauté.
            }
        }
    }

    /// <summary>
    /// <c>IMG:4278</c> — insère un enregistrement dans la chaîne <c>+6</c> de
    /// son élément, sur trois clés décroissantes.
    /// </summary>
    /// <remarks>
    /// Profondeur (<c>+0x10</c>), puis ordre (<c>+0x20</c>, que <c>cordspr</c>
    /// pose), puis priorité (<c>+1</c>) — toutes trois en signé. Le sens : un
    /// <c>jl</c> fait AVANCER dans la chaîne, un <c>jg</c> fait INSÉRER, donc la
    /// chaîne est décroissante et le tracé la parcourt de la tête à la queue,
    /// le lointain d'abord.
    /// <para>
    /// Deux règles qu'on ne devine pas : <c>IMG:4293</c> SAUTE un
    /// enregistrement dont l'état est négatif — un voisin pas encore rangé ne
    /// compte pas — et <c>IMG:42AD</c> tranche les égalités par l'état de
    /// l'arrivant : neuf (<c>0xFF</c>) devant, tout autre derrière.
    /// </para>
    /// </remarks>
    private void InsererTrie(int node, int rec)
    {
        var profondeur = Memory.ReadShort(rec + 0x10);
        var ordre = (sbyte)Memory.ReadByte(rec + 0x20);
        var priorite = (sbyte)Memory.ReadByte(rec + 1);
        var neuf = Memory.ReadByte(rec) == 0xFF;          // IMG:42AD

        var prec = node;
        var garde = 0;
        while (garde++ < 600)
        {
            var bx = Memory.ReadWord(prec + 6);
            if (bx == 0)                                  // IMG:4291 — la queue
                break;

            if ((sbyte)Memory.ReadByte(bx) < 0)           // IMG:4293
            {
                prec = bx;
                continue;
            }

            var d = Memory.ReadShort(bx + 0x10);          // IMG:4298
            if (d != profondeur)
            {
                if (profondeur > d)
                    break;
                prec = bx;
                continue;
            }

            var o = (sbyte)Memory.ReadByte(bx + 0x20);    // IMG:429F
            if (o != ordre)
            {
                if (ordre > o)
                    break;
                prec = bx;
                continue;
            }

            var pr = (sbyte)Memory.ReadByte(bx + 1);      // IMG:42A6
            if (pr != priorite)
            {
                if (priorite > pr)
                    break;
                prec = bx;
                continue;
            }

            if (neuf)                                     // IMG:42AD — devant
                break;

            prec = bx;
        }

        Memory.WriteWord(rec + 6, Memory.ReadWord(prec + 6));   // IMG:42B2
        Memory.WriteWord(prec + 6, (ushort)rec);
    }

    /// <summary>
    /// <c>IMG:291B</c> — l'octet de destination : où ranger le résultat <c>dx</c>.
    /// </summary>
    /// <remarks>
    /// Les opcodes qui produisent une valeur se terminent par un octet dispatché
    /// sur la table <c>0x29C</c> — les « autres tables » du §11 sont en réalité ce
    /// jeu de destinations, miroir des feuilles du décodeur : <c>06/08/0A</c>
    /// déplacement 16 bits (octet, mot, chaîne), <c>12/14/16</c> déplacement
    /// 8 bits, <c>0E/10/0C</c> indexés, <c>36</c> empile comme indice,
    /// <c>3A</c> jette le résultat (<c>IMG:7156 : add sp,2 / ret</c>).
    /// </remarks>
    private string ReadDestination(ref int p, bool add = false)
    {
        var d = Memory.ReadByte(p++);
        var verb = add ? "+=" : ":=";

        void Store(int addr, int size)
        {
            _lastStored = 0;
            // Pour les destinations indexees, la VALEUR a ete empilee par la
            // destination 38 avant les indices : le dernier pop la restitue
            // (IMG:7183 : mov dx, ss:[bx] apres le calcul d'adresse).
            var value = _indexStack.Count > 0 && d is 0x0C or 0x0E or 0x10 or 0x18 or 0x1A or 0x1C
                                              or 0x24 or 0x26 or 0x28 or 0x30 or 0x32 or 0x34
                ? _indexStack.Pop()
                : Dx;
            short final = add
                ? (short)((size == 1 ? Memory.ReadSByte(addr) : (short)Memory.ReadWord(addr)) + value)
                : value;
            if (size == 1)
                Memory.WriteByte(addr, (byte)final);
            else
                Memory.WriteWord(addr, (ushort)final);
            _lastStored = size == 1 ? (short)(sbyte)final : final;
            Dx = value;
        }

        switch (d)
        {
            // -- locales, deplacement 16 bits ---------------------------------
            case 0x06: { var o = (short)Memory.ReadWord(p); p += 2; Store(Context + o, 1); return $"{verb} var8[{o:X}]"; }
            case 0x08: { var o = (short)Memory.ReadWord(p); p += 2; Store(Context + o, 2); return $"{verb} var16[{o:X}]"; }
            case 0x0A: { var o = (short)Memory.ReadWord(p); p += 2; WriteCString(Context + o, LastString); return $"{verb} chaine[{o:X}]"; }
            case 0x0E: { var a = IndexedAddress(ref p, 1); Store(a, 1); return $"{verb} var8[@{a:X5}]"; }
            case 0x10: { var a = IndexedAddress(ref p, 2); Store(a, 2); return $"{verb} var16[@{a:X5}]"; }
            case 0x0C: { var a = IndexedAddress(ref p, 0); WriteCString(a, LastString); return $"{verb} chaine[@{a:X5}]"; }

            // -- locales, deplacement 8 bits ----------------------------------
            case 0x12: { var o = Memory.ReadByte(p++); Store(Context + o, 1); return $"{verb} var8[{o:X}]"; }
            case 0x14: { var o = Memory.ReadByte(p++); Store(Context + o, 2); return $"{verb} var16[{o:X}]"; }
            case 0x16: { var o = Memory.ReadByte(p++); WriteCString(Context + o, LastString); return $"{verb} chaine[{o:X}]"; }
            case 0x1A: { var a = IndexedAddress(ref p, 1, width: 1); Store(a, 1); return $"{verb} var8[@{a:X5}]"; }
            case 0x1C: { var a = IndexedAddress(ref p, 2, width: 1); Store(a, 2); return $"{verb} var16[@{a:X5}]"; }
            case 0x18: { var a = IndexedAddress(ref p, 0, width: 1); WriteCString(a, LastString); return $"{verb} chaine[@{a:X5}]"; }

            // -- globales (contexte racine) -----------------------------------
            case 0x1E: { var o = (short)Memory.ReadWord(p); p += 2; Store(_rootContext + o, 1); return $"{verb} glob8[{o:X}]"; }
            case 0x20: { var o = (short)Memory.ReadWord(p); p += 2; Store(_rootContext + o, 2); return $"{verb} glob16[{o:X}]"; }
            case 0x22: { var o = (short)Memory.ReadWord(p); p += 2; WriteCString(_rootContext + o, LastString); return $"{verb} globChaine[{o:X}]"; }
            case 0x26: { var a = IndexedAddress(ref p, 1, baseCtx: _rootContext); Store(a, 1); return $"{verb} glob8[@{a:X5}]"; }
            case 0x28: { var a = IndexedAddress(ref p, 2, baseCtx: _rootContext); Store(a, 2); return $"{verb} glob16[@{a:X5}]"; }
            case 0x24: { var a = IndexedAddress(ref p, 0, baseCtx: _rootContext); WriteCString(a, LastString); return $"{verb} globChaine[@{a:X5}]"; }

            // -- inter-objets --------------------------------------------------
            case 0x2A: { var c = CrossContext(ref p); var o = (short)Memory.ReadWord(p); p += 2; Store(c + o, 1); return $"{verb} objet8[{o:X}]"; }
            case 0x2C: { var c = CrossContext(ref p); var o = (short)Memory.ReadWord(p); p += 2; Store(c + o, 2); return $"{verb} objet16[{o:X}]"; }
            case 0x2E: { var c = CrossContext(ref p); var o = (short)Memory.ReadWord(p); p += 2; WriteCString(c + o, LastString); return $"{verb} objetChaine[{o:X}]"; }
            case 0x32: { var c = CrossContext(ref p); var a = IndexedAddress(ref p, 1, baseCtx: c); Store(a, 1); return $"{verb} objet8[@{a:X5}]"; }
            case 0x34: { var c = CrossContext(ref p); var a = IndexedAddress(ref p, 2, baseCtx: c); Store(a, 2); return $"{verb} objet16[@{a:X5}]"; }
            case 0x30: { var c = CrossContext(ref p); var a = IndexedAddress(ref p, 0, baseCtx: c); WriteCString(a, LastString); return $"{verb} objetChaine[@{a:X5}]"; }

            // -- pile d'indices et chainage -----------------------------------
            case 0x36:                                    // IMG:7393
                _indexStack.Push(Dx);
                return "-> pile d'indices";
            case 0x38:                                    // IMG:739A / 762B
            {
                // Empile la VALEUR, evalue les expressions d'indices jusqu'a
                // l'echappement (mode 3A), puis re-dispatche une destination.
                _indexStack.Push(Dx);
                try
                {
                    while (true)
                        Dx = EvalNode(ref p, 1);
                }
                catch (OperandEscape)
                {
                }

                return ReadDestination(ref p, add);
            }
            case 0x3A:                                    // IMG:7156 — jeter
                return "-> (jete)";
            default:
                throw new InvalidDataException($"destination {d:X2} non portee en {p - 1:X5}");
        }
    }

    private void WriteCString(int address, string s)
    {
        var bytes = System.Text.Encoding.Latin1.GetBytes(s);
        Memory.Write(address, bytes);
        Memory.WriteByte(address + bytes.Length, 0);
    }

    /// <summary>
    /// <c>IMG:69A6</c> — évalue un opérande avec sa valeur réelle. Point d'entrée
    /// externe : remet la pile d'indices à zéro (<c>mov bx, 0x277C</c>).
    /// </summary>
    private short Evaluate(ref int p)
    {
        _indexStack.Clear();
        Dx = EvalNode(ref p, 0);
        return Dx;
    }

    /// <summary>
    /// <c>IMG:69A9</c> et suivants — évalue un nœud. Les opérateurs « binaires »
    /// combinent le nœud fraîchement décodé avec la <b>valeur précédente</b> de
    /// <c>dx</c> : `x == 5` s'encode « feuille x » puis « 4A, feuille 5 ».
    /// </summary>
    private short EvalNode(ref int p, int depth)
    {
        if (depth > 24)
            throw new InvalidDataException($"imbrication > 24 en {p:X5}");

        var m = Memory.ReadByte(p++);
        // La table des modes va de 0x00 a 0xA8 — 85 entrees — et s'arrete la
        // parce que `cs:[0x1F2 + 0xAA]` est `cs:[0x29C]`, la table des
        // DESTINATIONS. Un octet de mode au-dela de 0xA8 y tomberait et
        // RANGERAIT au lieu d'evaluer ; le `default` du switch le signale.
        // Un octet IMPAIR lit un mot a cheval sur deux entrees : le binaire
        // sauterait n'importe ou, nous levons.
        if ((m & 1) != 0)
            throw new InvalidDataException($"mode impair {m:X2} en {p - 1:X5}");

        return EvalMode(m, ref p, depth);
    }

    /// <summary>Évalue le gestionnaire d'un mode — aussi appelé par les opcodes alias <c>E8</c>–<c>FF</c>.</summary>
    private short EvalMode(byte m, ref int p, int depth)
    {
        _modesVus[m]++;

        short Recurse(ref int q)
        {
            Cx = Dx;                                   // IMG:69A9 : mov cx, dx
            Dx = EvalNode(ref q, depth + 1);
            return Dx;
        }

        switch (m)
        {
            // -- feuilles : immediats -----------------------------------------
            case 0x00: { var v = (short)Memory.ReadSByte(p); p += 1; return Dx = v; }
            case 0x02: { var v = (short)Memory.ReadWord(p); p += 2; return Dx = v; }

            // -- feuille : chaine en ligne (IMG:69D0) — dx inchange -----------
            case 0x04:
            {
                LastString = Memory.ReadCString(p);
                p += Memory.CStringLength(p);
                return Dx;
            }

            // -- feuilles : variables es:[bp+depl], directes ------------------
            case 0x06: { var a = Context + (short)Memory.ReadWord(p); p += 2; return Dx = Memory.ReadSByte(a); }
            case 0x08: { var a = Context + (short)Memory.ReadWord(p); p += 2; return Dx = (short)Memory.ReadWord(a); }
            case 0x0A:
            {
                var a = Context + (short)Memory.ReadWord(p);
                p += 2;
                LastString = Memory.ReadCString(a);
                return Dx;
            }

            // -- feuilles : variables indexees (IMG:6C2E / 6C5B) --------------
            // Premier indice : dx. Dimensions supplementaires : la pile
            // d'indices, avec les pas ranges juste avant la variable.
            case 0x0E: return Dx = Memory.ReadSByte(IndexedAddress(ref p, 1));
            case 0x10: return Dx = (short)Memory.ReadWord(IndexedAddress(ref p, 2));
            case 0x0C:
            {
                LastString = Memory.ReadCString(IndexedAddress(ref p, 0));
                return Dx;
            }

            // -- feuilles : deplacement 8 bits (IMG:6A52..6AA6) ---------------
            case 0x12: { var a = Context + Memory.ReadByte(p); p += 1; return Dx = Memory.ReadSByte(a); }
            case 0x14: { var a = Context + Memory.ReadByte(p); p += 1; return Dx = (short)Memory.ReadWord(a); }
            case 0x16:
            {
                LastString = Memory.ReadCString(Context + Memory.ReadByte(p));
                p += 1;
                return Dx;
            }
            case 0x1A: return Dx = Memory.ReadSByte(IndexedAddress(ref p, 1, width: 1));
            case 0x1C: return Dx = (short)Memory.ReadWord(IndexedAddress(ref p, 2, width: 1));
            case 0x18:
            {
                var idx18 = Dx;
                var disp18 = Memory.ReadByte(p);
                var a18 = IndexedAddress(ref p, 0, width: 1);
                LastString = Memory.ReadCString(a18);
                if (_octetsExpression)
                    System.Console.Error.WriteLine(
                        $"CHAINE tic {Tick} : chaine[{idx18}] depl {disp18:X2} "
                        + $"pas {Memory.ReadByte(Context + disp18 - 2)} "
                        + $"dims {Memory.ReadByte(Context + disp18 - 1)} "
                        + $"-> {a18:X5} = « {LastString} »");
                return Dx;
            }

            // -- feuilles : globales, relatives au contexte racine (IMG:6ACD..) --
            case 0x1E: { var a = _rootContext + (short)Memory.ReadWord(p); p += 2; return Dx = Memory.ReadSByte(a); }
            case 0x20: { var a = _rootContext + (short)Memory.ReadWord(p); p += 2; return Dx = (short)Memory.ReadWord(a); }
            case 0x22:
            {
                LastString = Memory.ReadCString(_rootContext + (short)Memory.ReadWord(p));
                p += 2;
                return Dx;
            }
            case 0x26: return Dx = Memory.ReadSByte(IndexedAddress(ref p, 1, baseCtx: _rootContext));
            case 0x28: return Dx = (short)Memory.ReadWord(IndexedAddress(ref p, 2, baseCtx: _rootContext));
            case 0x24:
            {
                LastString = Memory.ReadCString(IndexedAddress(ref p, 0, baseCtx: _rootContext));
                return Dx;
            }

            // -- feuilles : inter-objets (IMG:6B5C..) -------------------------
            // Le premier mot designe la variable LOCALE qui contient l'offset
            // d'objet ; le second est le deplacement chez cet objet.
            case 0x2A: { var c = CrossContext(ref p); var a = c + (short)Memory.ReadWord(p); p += 2; return Dx = Memory.ReadSByte(a); }
            case 0x2C: { var c = CrossContext(ref p); var a = c + (short)Memory.ReadWord(p); p += 2; return Dx = (short)Memory.ReadWord(a); }
            case 0x2E:
            {
                var c = CrossContext(ref p);
                LastString = Memory.ReadCString(c + (short)Memory.ReadWord(p));
                p += 2;
                return Dx;
            }
            case 0x32: { var c = CrossContext(ref p); return Dx = Memory.ReadSByte(IndexedAddress(ref p, 1, baseCtx: c)); }
            case 0x34: { var c = CrossContext(ref p); return Dx = (short)Memory.ReadWord(IndexedAddress(ref p, 2, baseCtx: c)); }
            case 0x30:
            {
                var c = CrossContext(ref p);
                LastString = Memory.ReadCString(IndexedAddress(ref p, 0, baseCtx: c));
                return Dx;
            }

            // -- bibliotheque : operations binaires sur chaines ----------------
            // `call 69B8` fait tourner les tampons puis evalue le second
            // operande chaine ; le premier est dans l'ancien tampon.
            case 0x88:                                    // IMG:7108 — concatenation
            {
                var first = LastString;
                Dx = EvalNode(ref p, depth + 1);
                LastString = first + LastString;
                return Dx;
            }
            // -- comparaisons de chaînes (IMG:70AE, 70BD, 70CC, 70DB, 70EA, 70F9)
            // Chacune fait `call 0x69B8` — l'entrée du décodeur qui ÉCHANGE les
            // deux accumulateurs avant de décoder — puis `call 0x6FF2`, et
            // rend -1 ou 0 selon la condition. Après l'échange, `ss:[0C5A]`
            // porte l'opérande de gauche et `ss:[0C58]` celui de droite.
            case 0x8A or 0x8C or 0x8E or 0x90 or 0x92 or 0x94:
            {
                (LastString, _chaineB) = (_chaineB, LastString);   // IMG:69B8
                Dx = EvalNode(ref p, depth + 1);
                // IMG:6FF4/6FF9 chargent les DEUX pointeurs au moment de
                // comparer, pas avant de décoder : si la sous-expression touche
                // au second accumulateur — une comparaison imbriquée, un
                // mode 98 — c'est son état d'APRÈS qui compte.
                var c = ComparerChaines(_chaineB, LastString);     // IMG:6FF2
                return Dx = (short)(m switch
                {
                    0x8A => c == 0 ? -1 : 0,
                    0x8C => c != 0 ? -1 : 0,
                    0x8E => c <= 0 ? -1 : 0,
                    0x90 => c >= 0 ? -1 : 0,
                    0x92 => c < 0 ? -1 : 0,
                    _ => c > 0 ? -1 : 0,
                });
            }

            // -- la pile de chaînes (IMG:7093 / IMG:7097) ---------------------
            // `96` recopie la chaîne courante dans le tampon descendant, du
            // dernier octet vers le premier (`IMG:702D`) : elle s'y retrouve à
            // l'endroit. `98` échange les deux accumulateurs puis dépile dans
            // le second (`IMG:707F`). Ni l'un ni l'autre ne touche à `dx`.
            case 0x96:                                    // IMG:7093 -> 702D
                _pileChaines.Push(LastString);
                return Dx;

            case 0x98:                                    // IMG:7097 -> 707F
                (LastString, _chaineB) = (_chaineB, LastString);
                _chaineB = _pileChaines.Count > 0 ? _pileChaines.Pop() : "";
                return Dx;

            // -- la FIN d'une chaîne (IMG:6E13) -------------------------------
            // Dépile une chaîne, va jusqu'à son zéro terminal, recule de `dx`
            // caractères — sans passer avant le début (`IMG:6E2B`) — et recopie
            // à partir de là. C'est un `right$`.
            case 0x7E:
            {
                var s7E = _pileChaines.Count > 0 ? _pileChaines.Pop() : "";   // IMG:704C
                // `dx` négatif ferait reculer si APRÈS le zéro, dans ce qui
                // traîne au-delà de la chaîne. Le portage rend vide.
                LastString = Dx <= 0 ? "" : Dx >= s7E.Length ? s7E : s7E[^Dx..];
                return Dx;
            }

            // -- UN caractère, et c'est un défaut (IMG:6E4F) ------------------
            // Le gestionnaire dépile un décalage (mot), dépile une chaîne, puis
            // recopie **un seul** octet du décalage vers le début. Il n'a AUCUN
            // retour de boucle — les octets `4A AC AA 4A 84 C0 74 08 85 D2 79
            // 04` ne bouclent pas, et rien dans l'image ne saute à l'intérieur.
            // Le zéro terminal n'est écrit que si `dx`, décrémenté deux fois,
            // devient négatif : au-delà d'une longueur de 1, la chaîne garde la
            // queue de celle qu'on vient de dépiler. C'est un `mid$` qui ne
            // sait faire qu'un caractère. Reproduit tel quel.
            case 0x80:
            {
                var decalage = (ushort)(_indexStack.Count > 0 ? _indexStack.Pop() : (short)0);
                var s80 = _pileChaines.Count > 0 ? _pileChaines.Pop() : "";   // IMG:704C
                var c80 = decalage < s80.Length ? s80[decalage] : '\0';
                LastString = c80 == '\0' ? ""                        // IMG:6E74
                    : Dx - 2 >= 0 ? c80 + (s80.Length > 1 ? s80[1..] : "")   // IMG:6E78
                    : c80.ToString();                                // IMG:6E7A
                return Dx = (short)(Dx - 2);                         // les deux `dec dx`
            }

            case 0x9A:                                    // IMG:6E9E — chaine -> nombre
            {
                var s = LastString.Trim();
                var neg = s.StartsWith('-');
                if (neg)
                    s = s[1..];
                var hex = s.StartsWith('$');
                if (hex)
                    s = s[1..];
                short v = 0;
                foreach (var ch in s)
                {
                    var digit = hex ? Convert.ToInt32(ch.ToString(), 16) : ch - '0';
                    if (digit < 0 || digit >= (hex ? 16 : 10))
                        break;
                    v = (short)(v * (hex ? 16 : 10) + digit);
                }

                return Dx = neg ? (short)-v : v;
            }
            case 0x9C:                                    // IMG:6F55 — fichier existe ?
            {
                var exists = FindGameFile(LastString) is not null;
                _trace.Note($"mode 9C fichier « {LastString} » -> "
                            + (exists ? "present" : "absent"));
                return Dx = (short)(exists ? -1 : 0);
            }
            case 0x9E:                                    // IMG:6F45 — caractere -> chaine
                LastString = ((char)(Dx & 0xFF)).ToString();
                return Dx;
            case 0xA6:                                    // IMG:6DDE — zero
                return Dx = 0;
            // IMG:6F6D — sélection du lecteur. `a`/`A` et `b`/`B` valident une
            // disquette (INT 11h pour compter les unités, puis un gestionnaire
            // d'erreur critique) ; `c`/`C` sélectionne sans rien valider
            // (IMG:6FAD) ; `?` rend le lecteur courant (IMG:6FBA, INT 21h
            // AH=19h). Le résultat est la lettre, ou 0 si le lecteur manque.
            // Ce portage tourne depuis un répertoire de disque dur : pas de
            // disquette, le jeu est « en C: ».
            case 0xA0:
            {
                var lettre = (char)(Dx & 0xFF);
                Dx = lettre switch
                {
                    'c' or 'C' or '?' => (short)'C',
                    _ => (short)0,
                };
                _trace.Note($"mode A0 lecteur « {lettre} » -> "
                            + (Dx == 0 ? "aucun" : ((char)Dx).ToString()));
                return Dx;
            }

            case 0xA2 or 0xA4 or 0xA8:                    // requetes moteur / disque
                _trace.Note($"mode {m:X2} (moteur) en {p - 1:X5} : rend 0");
                return Dx = 0;

            // -- bibliotheque : chaines et requetes moteur (modes etendus, §K) --
            case 0x7C:                                    // IMG:6DFE — tronquer
            {
                var n = Dx & 0xFF;
                if (n < LastString.Length)
                    LastString = LastString[..n];
                return Dx;
            }
            case 0x82:                                    // IMG:6E83 — longueur
                return Dx = (short)LastString.Length;
            case 0x84:                                    // IMG:6F2B — premier caractere
                return Dx = (short)(LastString.Length > 0 ? LastString[0] : 0);
            case 0x86:                                    // IMG:6F38 — nombre -> chaine
                LastString = Dx.ToString();
                _conversionsNombre++;
                return Dx;

            // IMG:6DB4 -> IMG:1424 : le code traduit de la derniere touche,
            // cs:[0x318]. C'est de l'ASCII — la boucle d'attente du titre y
            // compare 0x1B (Echap), un raccourci 0x78 (« x »).
            case 0x6A: return Dx = Clavier.Derniere;

            // IMG:6DC8 -> IMG:1431 : `int 16h ah=02` masque par 0x1F. Bits :
            // 0 majuscule droite, 1 majuscule gauche, 2 controle, 3 alternative,
            // 4 arret defilement. Le gestionnaire d'apres tic de MAIN teste
            // `oshiftkey & 0x0C` — controle ou alternative.
            case 0x74: return Dx = Clavier.Modificateurs;

            // IMG:6DD6 -> IMG:1334 : la manette. Sans manette declaree
            // (`J0` dans START.STP) la routine rend zero par IMG:13EC ; le
            // script compare a 0x7F, donc « au repos ».
            case 0x6E: return Dx = 0;

            // IMG:0F49 — la classe video detectee : 2000 + {0 CGA, 1, 2 EGA,
            // 4 VGA}. ss:[2894] vaut 5 sur VGA (§B) -> 2004. Repondre 0 faisait
            // suivre au script le chemin CGA.
            case 0x78: return Dx = 2004;

            // IMG:1451 — les jauges. `0`/`1` : la place libre des deux tas, en
            // kilo-octets ; `2`/`3` : deux compteurs ; `4` : le nombre
            // d'enregistrements libres (IMG:1545 parcourt ss:[0BEC]) ; une
            // lettre : la place libre du lecteur (INT 21h AH=36h, ramenée au
            // kilo-octet et plafonnée à 32000 par IMG:1596).
            case 0x76:
            {
                var q = Dx;
                if (q is >= (short)'A' and <= (short)'D' or >= (short)'a' and <= (short)'d')
                {
                    Dx = (short)DiskFreeKb();
                    _trace.Note($"mode 76 place libre « {(char)q} » -> {Dx} ko");
                    return Dx;
                }

                switch (q)
                {
                    case 0:
                    case 1:
                        Dx = (short)Math.Min(32000, (Memory.Size - _loadPtr) / 1000);
                        break;
                    case 4:
                    {
                        var n = 0;
                        for (var r = _recordFreeHead; r != 0 && n < 4000; r = Memory.ReadWord(r + 4))
                            n++;
                        Dx = (short)n;
                        break;
                    }
                    default:
                        _trace.Note($"mode 76 requete {q} en {p - 1:X5} : rend 0");
                        Dx = 0;
                        break;
                }

                return Dx;
            }

            // IMG:6DD0 -> IMG:143C `ogetkey` : attend qu'une touche vienne,
            // puis qu'elle reparte, et rend son code. L'original fige la VM
            // pendant ce temps ; nous demandons la touche a l'hote, qui lui
            // continue de pomper ses evenements.
            case 0x7A:
            {
                var touche = AttendreTouche?.Invoke() ?? Clavier.Derniere;
                Clavier.Vider();
                return Dx = touche;
            }

            // -- sequence d'expressions (IMG:7150 : call 69AB / jmp) ----------
            // Evalue des expressions en boucle jusqu'a l'echappement 3A. La
            // valeur de la sequence est celle de la derniere expression.
            case 0x38:
                try
                {
                    while (true)
                        Dx = EvalNode(ref p, depth + 1);
                }
                catch (OperandEscape)
                {
                }

                return Dx;

            // -- echappement (IMG:7156 : add sp,2 / ret) ----------------------
            // L'annexe B le classait « feuille de 8 octets ». C'est la sortie
            // de la boucle de sequence et des destinations indexees.
            case 0x3A:
                throw new OperandEscape(p);

            // -- pile d'indices -----------------------------------------------
            case 0x40: _indexStack.Push(Dx); return Dx;               // IMG:7140
            case 0x36:                                                // IMG:7147
            {
                var old = Cx;
                Cx = _indexStack.Count > 0 ? _indexStack.Pop() : (short)0;
                return Dx = old;
            }

            // -- unaires ------------------------------------------------------
            case 0x60: return Dx = (short)-Dx;
            case 0x62: return Dx = Math.Abs(Dx);
            case 0x64: return Dx = NextRandom(Dx);                    // IMG:6D7B

            // IMG:6DE2 — le tirage REPRODUCTIBLE. Il ne touche pas a la graine
            // globale : la sienne est un mot depile de la pile d'expression
            // (`mov ax, ss:[bx]` / `add bx,2` — la meme que `opushacc`), tourne
            // de six bits a droite avant le pas du generateur. Rien n'est range
            // en retour, donc la meme graine rend toujours le meme tirage.
            // C'est ce qui donne a une case de carte un decor stable d'un
            // passage a l'autre, sans avoir a le memoriser.
            case 0x70:
            {
                var graine = (ushort)(_indexStack.Count > 0 ? _indexStack.Pop() : (short)0);
                graine = (ushort)((graine >> 6) | (graine << 10));    // ror ax, 6
                graine = (ushort)(graine * 0x7AB7 + 0xF881);          // IMG:6D89
                return Dx = (short)((graine * (ushort)Dx) >> 16);     // mul dx
            }
            case 0x66: return Dx = (short)Math.Sign(Dx);
            case 0x68: return Dx = (short)~Dx;                        // IMG:6DA2 — pas un binaire
            case 0x6C: return Dx;                                     // ret nu
            // IMG:5854 — dépile un mot de l'anneau de messages de la tâche.
            // Rend -1 quand la tête de lecture a rejoint la tête d'écriture, et
            // désarme alors le gestionnaire « avant ». C'est ce que lit la
            // boucle « tant qu'il y a un message » en tête de ce gestionnaire.
            case 0x72:
            {
                var lecture = (short)Memory.ReadWord(Context - 0x1E);
                if (lecture == (short)Memory.ReadWord(Context - 0x1C))
                    return Dx = -1;                       // IMG:585E

                var taille = (short)Memory.ReadWord(
                    Memory.ReadFarPointer(Context + FieldScriptBlock) + 0x16);
                Dx = (short)Memory.ReadWord(Context + lecture);

                lecture += 2;                             // IMG:586E
                if (lecture >= -0x34)
                    lecture -= taille;
                Memory.WriteWord(Context - 0x1E, (ushort)lecture);

                if (lecture == (short)Memory.ReadWord(Context - 0x1C))
                    Memory.WriteByte(Context - 0x24,      // IMG:5882 — plus rien
                        (byte)(Memory.ReadByte(Context - 0x24) & 0x7F));
                return Dx;
            }

            // -- binaires : `call 69A9` puis l'opération sur (dx, cx) ---------
            // Le décodeur pose `cx = dx` avant d'évaluer l'opérande droite ; le
            // gestionnaire relit **cx tel qu'il est ensuite**, pas une copie
            // prise avant. La distinction n'est visible que si l'opérande droite
            // touche cx — et c'est justement ce que fait le mode 36, qui rend
            // `dx = cx` et dépile dans cx. L'idiome `40 … 44 36` (empiler,
            // calculer, ou-avec-le-dépilé) en dépend : avec une copie, la boucle
            // d'attente de l'écran-titre ne voyait jamais la touche.
            case 0x42: Recurse(ref p); return Dx = (short)(Dx & Cx);
            case 0x44: Recurse(ref p); return Dx = (short)(Dx | Cx);
            case 0x46: Recurse(ref p); return Dx = (short)(Dx ^ Cx);
            case 0x48: Recurse(ref p); return Dx = (short)~(Dx ^ Cx);
            case 0x4A: Recurse(ref p); return Dx = (short)(Dx == Cx ? -1 : 0);
            case 0x4C: Recurse(ref p); return Dx = (short)(Dx != Cx ? -1 : 0);
            case 0x4E: Recurse(ref p); return Dx = (short)(Cx <= Dx ? -1 : 0);
            case 0x50: Recurse(ref p); return Dx = (short)(Cx >= Dx ? -1 : 0);
            case 0x52: Recurse(ref p); return Dx = (short)(Cx < Dx ? -1 : 0);
            case 0x54: Recurse(ref p); return Dx = (short)(Cx > Dx ? -1 : 0);
            case 0x56: Recurse(ref p); return Dx = (short)(Dx + Cx);
            case 0x58: Recurse(ref p); return Dx = (short)(Cx - Dx);   // IMG:6D3C
            case 0x5A:                                                 // reste (IMG:6D41)
            {
                Recurse(ref p);
                var r5A = Dx == 0 ? (short)1 : Dx;
                return Dx = (short)(Cx % r5A);
            }
            case 0x5C:                                                 // quotient (IMG:6D53)
            {
                Recurse(ref p);
                var r5C = Dx == 0 ? (short)1 : Dx;
                return Dx = (short)(Cx / r5C);
            }
            case 0x5E: Recurse(ref p); return Dx = (short)(Dx * Cx);

            default:
                throw new InvalidDataException(
                    $"mode {m:X2} sans semantique portee en {p - 1:X5}"
                    + (m > 0xA8 ? " — au-dela de 0xA8, la table des destinations" : ""));
        }
    }

    /// <summary>
    /// <c>IMG:6C2E</c> / <c>6C5B</c> — adresse d'un élément de tableau. Une variable
    /// tableau porte ses métadonnées <b>juste avant</b> ses données : nombre de
    /// dimensions supplémentaires en <c>[var-1]</c>, pas en remontant depuis
    /// <c>[var-2]</c>.
    /// </summary>
    private int IndexedAddress(ref int p, int elementSize, int width = 2, int baseCtx = -1)
    {
        var ctx = baseCtx < 0 ? Context : baseCtx;
        int disp;
        if (width == 1)
        {
            disp = Memory.ReadByte(p);
            p += 1;
        }
        else
        {
            disp = (short)Memory.ReadWord(p);
            p += 2;
        }

        // IMG:06C31 — le nombre de dimensions est en `off - 1`, et `di` part de
        // `off - 2`. Mais la boucle fait `sub di,2` AVANT `mul es:[di]`
        // (IMG:06C48) : le premier pas se lit donc en **off − 4**, le suivant en
        // off − 6, etc. C'est exactement là que `cdim` les range (op_29 écrit
        // `off - 4 - 2k`) ; `off - 2` ne porte que la taille d'un élément.
        //
        // Lire un cran trop haut prenait cette taille pour un pas : tout accès
        // à un tableau d'au moins une dimension tombait à côté. L'introduction
        // n'en indexe aucun, d'où un défaut resté invisible jusqu'à `param.io`.
        var dims = Memory.ReadByte(ctx + disp - 1);

        // IMG:06C2E indexe un tableau d'octets (`add ax,dx`), IMG:06C5B un
        // tableau de mots (`add dx,dx` puis `add ax,dx`) — deux pas figés dans
        // le code. Mais IMG:06C8A, celui des tableaux de CHAINES, lit son pas
        // dans la variable elle-même : `mov al, es:[di]` sur l'octet `var-2`,
        // puis `mul dx`. Une chaîne n'a pas de taille universelle ; c'est le
        // compilateur qui range la sienne là.
        //
        // Passer 1 pour ces modes-là faisait tomber l'index au caractère près
        // au lieu de la chaîne près : le nom du deuxième personnage devenait la
        // deuxième lettre du premier.
        var pas = elementSize > 0 ? elementSize : Memory.ReadByte(ctx + disp - 2);
        var addr = disp + Dx * pas;
        var stride = ctx + disp - 2;
        for (var k = 0; k < dims; k++)
        {
            var idx = _indexStack.Count > 0 ? _indexStack.Pop() : (short)0;
            stride -= 2;
            addr += idx * (short)Memory.ReadWord(stride);
        }

        return ctx + addr;
    }

    /// <summary>
    /// <c>IMG:3415</c>/<c>341B</c> — crée les entités d'un bloc. Un bloc dont le
    /// premier octet a le bit 7 (et n'est pas la sentinelle <c>0xFE</c>) porte
    /// <c>[+1]</c> descripteurs de 8 octets : (sous-bloc | miroir en bit 15,
    /// Δx, Δy, Δz) — chaque couche est créée à la position cumulée.
    /// </summary>
    /// <summary>
    /// <c>putfin</c> — après une pose complète, les enregistrements de la clé
    /// qu'aucune couche n'a réclamés sont RETIRÉS.
    /// </summary>
    /// <remarks>
    /// <para>
    /// C'est la moitié manquante du recyclage. Le parcours de couche
    /// (<c>getelem</c>, <c>IMG:34BC</c>) prend les enregistrements restés à
    /// l'état <c>0</c> et les marque <c>2</c> ; ceux qui restent à <c>0</c> à la
    /// fin n'ont servi à personne. Une pose de quatre couches suivie d'une pose
    /// de trois — ce que fait l'animation d'un monstre — laissait sinon le
    /// quatrième dans la chaîne, jamais réclamé, jamais libéré, tracé
    /// indéfiniment à sa dernière position. C'était la seconde tête (§AS).
    /// </para>
    /// <para>
    /// Le nettoyage ne vaut qu'au niveau le PLUS EXTÉRIEUR (<c>fmuldes == 0</c>
    /// chez le second interprète, <c>ss:[0C13]</c> ici) : au milieu d'une pile
    /// de couches, les enregistrements des couches suivantes sont encore à
    /// zéro et les retirer les priverait de leur place.
    /// </para>
    /// <para>
    /// Il ne touche que la chaîne de la TÂCHE COURANTE et que la clé posée :
    /// un enregistrement d'une autre tâche, ou d'une autre priorité, n'est
    /// jamais candidat.
    /// </para>
    /// </remarks>
    private int RamasserNonReclames(short element, sbyte key)
    {
        if (!_ramasserNonReclames)
            return 0;

        var retires = 0;
        var garde = 0;
        while (garde++ < 600)
        {
            var (prev, rec, exact) = FindRecordSlot(element, key);
            var cible = 0;
            var ciblePrev = 0;
            while (exact && rec != 0)
            {
                if (Memory.ReadByte(rec) == 0)
                {
                    (cible, ciblePrev) = (rec, prev);
                    break;
                }

                (prev, rec, exact) = NextSameKey(rec, element, key);
            }

            if (cible == 0)
                break;

            UnlinkRecord(ciblePrev, cible, element);
            retires++;
        }

        _enrRamasses += retires;
        return retires;
    }

    /// <summary>Combien de fois un nombre a ete converti en chaine (mode 86).</summary>
    public long ConversionsNombre => _conversionsNombre;

    private long _conversionsNombre;

    private long _enrRamasses;

    /// <summary>Combien d'enregistrements non réclamés ont été ramassés.</summary>
    public long EnregistrementsRamasses => _enrRamasses;

    /// <summary><c>ISHAR_PUTFIN=0</c> — laisse les non réclamés dans la chaîne.</summary>
    private readonly bool _ramasserNonReclames =
        Environment.GetEnvironmentVariable("ISHAR_PUTFIN") != "0";

    /// <returns>Le nombre d'enregistrements créés.</returns>
    private int SpawnEntity(short x, short y, short z, short blockIdx, short prio, bool mirror)
    {
        // IMG:3A4A / 39F5 — l'ENTREE de la table +0x0E du bloc courant. C'est
        // elle que le contexte stocke (bp-0x14) ; le bloc se resout a chaque pas.
        int EntryOf(int idx)
        {
            // IMG:39F5 — ss:[0C15] fait prendre le bloc de la RACINE (IMG:3A3F :
            // bp = ss:[0BF6]) et non celui de la tache : c'est ainsi que les
            // glyphes de texte sont cherches dans la table de MAIN.
            var ctx = _useRootBlocks ? _rootContext : Context;
            var blk = Memory.ReadFarPointer(ctx + FieldScriptBlock);
            var t = blk + Memory.ReadWord(blk + 0x0E);
            var t2 = t + Memory.ReadWord(t);
            return t2 + 4 * idx;
        }

        var entry = EntryOf(blockIdx);
        var child = BlockOf(entry);
        var flags = Memory.ReadByte(child);
        var created = 0;

        if ((flags & 0x80) != 0 && flags != 0xFE)
        {
            // IMG:3435..34AD : `mov cl,[bx+1] / inc cx / ... / loop` — la boucle
            // decremente avant le premier tour : [child+1] couches, pas +1.
            var count = Memory.ReadByte(child + 1);
            var q = child + 2;
            var wasInLayer = _inLayer;
            _inLayer = true;                              // IMG:3455 — ss:[0C13]
            for (var k = 0; k < count; k++)
            {
                var sub = Memory.ReadWord(q);
                var dx = (short)Memory.ReadWord(q + 2);
                var dy = (short)Memory.ReadWord(q + 4);
                var dz = (short)Memory.ReadWord(q + 6);

                // IMG:3465 nie Δx selon ss:[0C12] tel qu'il est **avant** que
                // le bit 15 de la couche ne le bascule (IMG:3490, plus loin).
                // Prendre le drapeau d'après renvoyait la moitié gauche d'un
                // décor en deux volets à x négatif, donc hors de l'écran.
                var nx = (short)(x + (mirror ? -dx : dx));
                var m = mirror ^ ((sub & 0x8000) != 0);   // IMG:3488 : bit 15
                created += CreateRecord(EntryOf(sub & 0x7FFF),
                    nx, (short)(y + dy), (short)(z + dz), prio, m)
                    ? 1
                    : 0;
                q += 8;
            }

            _inLayer = wasInLayer;
        }
        else
        {
            created = CreateRecord(entry, x, y, z, prio, mirror) ? 1 : 0;
        }

        // `putfin` : au niveau le plus exterieur seulement.
        if (!_inLayer && !_forceNewRecord)
            RamasserNonReclames((short)Memory.ReadWord(Context - 0x16), (sbyte)prio);

        return created;
    }

    /// <summary>
    /// <c>IMG:34B7</c>..<c>IMG:3552</c> — place une entité. La liste des
    /// enregistrements d'une tâche est <b>triée par (élément, priorité)</b> et
    /// <c>IMG:35CF</c> y cherche la clé avant tout : un enregistrement de même
    /// clé est <b>recyclé</b>, <c>IMG:3626</c> n'alloue que si elle manque.
    /// C'est ce qui borne le nombre d'entités — un script qui recrée les mêmes
    /// entités à chaque tic réutilise les mêmes enregistrements au lieu d'en
    /// empiler une copie par image.
    /// </summary>
    private bool CreateRecord(int entryAddr, short x, short y, short z, short prio, bool mirror)
    {
        var element = (short)Memory.ReadWord(Context - 0x16);   // IMG:35D9 — es:[bp-16]

        // Un enregistrement range dans un element que le trace ne parcourt pas
        // est INVISIBLE, et rien ne le signale : `DisplayList` itere
        // `ElementIds`, et ce qui n'y est pas n'est jamais regarde — donc jamais
        // compte comme rejete non plus. C'est l'angle mort exact entre « la
        // chaine de la tache » et « la chaine de l'element ».
        if (!ElementIds.Contains(element))
        {
            _recElementInconnu++;
            if (_dernierElementInconnu != element)
            {
                _dernierElementInconnu = element;
                _trace.Note($"entite rangee dans l'element {element:X} — hors de la liste tracee");
            }
        }

        var key = (sbyte)prio;                                  // IMG:35DD — ss:[0C0E]
        var (prev, rec, exact) = FindRecordSlot(element, key);

        // IMG:34BC — dans une pile de couches (ss:[0C13]) ou pour un glyphe de
        // texte (ss:[0C14]), on parcourt la suite des enregistrements de même
        // clé jusqu'à en trouver un déjà posé, plutôt que de reprendre le
        // premier venu. Sans quoi tous les caractères d'une ligne se
        // réduiraient à un seul.
        if (_inLayer || _forceNewRecord)
            while (exact && Memory.ReadByte(rec) != 0)
                (prev, rec, exact) = NextSameKey(rec, element, key);

        if (!exact)
        {
            rec = AllocateRecord(prev, rec, element, key);
            if (rec == 0)
            {
                _trace.Note("creation d'entite : plus d'enregistrements libres");
                return false;
            }

            if (_espionEnr)
                System.Console.Error.WriteLine(
                    $"ENR tic {Tick} : ALLOUE {rec:X5} element {element:X} cle {key} "
                    + $"couche {_inLayer} (contexte {Context:X5})");
        }
        else
        {
            // La sonde ne doit RIEN changer : elle se lit avant le marquage et
            // ne se met pas sur son chemin. Une premiere version l'avait placee
            // en `else if`, ce qui avalait le `WriteByte(rec, 2)` des que
            // ISHAR_ENR etait mis — et faisait « constater » que quatre couches
            // se rabattaient sur un seul enregistrement. L'instrument fabriquait
            // le defaut qu'il servait a chercher.
            if (_espionEnr)
                System.Console.Error.WriteLine(
                    $"ENR tic {Tick} : reutilise {rec:X5} etat {Memory.ReadByte(rec):X2} "
                    + $"element {element:X} cle {key} couche {_inLayer} "
                    + $"(contexte {Context:X5})");

            if ((sbyte)Memory.ReadByte(rec) >= 0)
                Memory.WriteByte(rec, 2);                // IMG:34F1 — à replacer
        }

        // IMG:034F7/034FA — l'ENTREE de table, en pointeur lointain. `IMG:3A4A`
        // rend `bx` = offset et `ax` = ds, et ce `ds` est celui du bloc qu'il
        // vient d'ouvrir : celui de la tâche, ou celui de la RACINE quand
        // `ss:[0C15]` est posé (`IMG:3A6F` : `bp = ss:[0BF6]`).
        //
        // Prendre toujours le segment de la tâche coupait le pointeur en deux :
        // l'offset était calculé contre un segment qui n'était pas le sien, et
        // la relecture tombait ailleurs — un multiple de 0x10000 plus loin. Les
        // glyphes de texte sont exactement ce cas, puisque la police vit dans la
        // table de MAIN : tout texte imprimé par une tâche AUTRE que la racine
        // existait, occupait son enregistrement, et ne se dessinait jamais. Le
        // nom du personnage manquait dans le bandeau, et rien ne le signalait.
        var ctxBloc = _useRootBlocks ? _rootContext : Context;
        var seg = Memory.ReadWord(ctxBloc + FieldScriptBlock + 2);
        Memory.WriteWord(rec + 0x12, (ushort)(entryAddr - seg * MainImage.Paragraph));
        Memory.WriteWord(rec + 0x14, seg);
        Memory.WriteByte(rec + 0x23, (byte)(mirror ? 1 : 0));   // IMG:034FD

        // IMG:03505..03552 — l'enregistrement prend une PHOTOGRAPHIE des champs
        // de la tâche au moment où il naît. Ce n'est pas un détail : la tâche
        // les rechange ensuite pour l'entité suivante, et c'est la copie, pas
        // l'original, que la passe d'affichage relira.
        //
        //   rec+0x1E <- bp-0x2A   `clinking`
        //   rec+0x20 <- bp-0x2B   `cordspr`  — la clé de tri du MILIEU
        //   rec+0x24 <- bp-0x2C   `calign`
        //   rec+0x25 <- bp-0x2D   `calign`, second octet
        //   rec+0x1C <- bp-0x25   `credon` / `credoff`
        //
        // Et une retombée quand la réduction est active (`bp-0x25` positif) :
        // les deux octets d'`op_C7` prennent le relais, et si le second est
        // négatif c'est l'ÉLÉMENT qui fournit le sien, en `+0x1F`.
        Memory.WriteWord(rec + 0x1E, Memory.ReadWord(Context - 0x2A));
        Memory.WriteByte(rec + 0x20, Memory.ReadByte(Context - 0x2B));
        Memory.WriteByte(rec + 0x24, Memory.ReadByte(Context - 0x2C));
        Memory.WriteByte(rec + 0x25, Memory.ReadByte(Context - 0x2D));

        var reduction = Memory.ReadByte(Context - 0x25);
        Memory.WriteByte(rec + 0x1C, reduction);
        if ((sbyte)reduction >= 0)                              // IMG:0352A
        {
            Memory.WriteByte(rec + 0x1D, Memory.ReadByte(Context - 0x27));
            var c26 = Memory.ReadByte(Context - 0x26);
            Memory.WriteByte(rec + 0x1C, c26);
            if ((sbyte)c26 < 0)                                 // IMG:0353C
            {
                var el = _rootContext + (short)Memory.ReadWord(Context - 0x16);
                Memory.WriteByte(rec + 0x1D, 0);
                Memory.WriteByte(rec + 0x1C, Memory.ReadByte(el + 0x1F));
            }
        }

        // IMG:3554 — la position est relative à celle de la tâche (ss:[0BFA..0BFE],
        // posé par IMG:3C76 depuis es:[bp+0..+4]).
        Memory.WriteWord(rec + 0x16, (ushort)(x + (short)Memory.ReadWord(Context)));
        Memory.WriteWord(rec + 0x18, (ushort)(y + (short)Memory.ReadWord(Context + 2)));
        Memory.WriteWord(rec + 0x1A, (ushort)(z + (short)Memory.ReadWord(Context + 4)));

        if (JournalSac)
        {
            _posesDuTic[Context] = _posesDuTic.GetValueOrDefault(Context) + 1;
            _derniereTachePose = Context;
        }

        _trace.Note($"entite : enr. {rec:X5}, element {element:X}, entree {entryAddr:X5}, "
                    + $"({x},{y},{z}) prio {prio}{(mirror ? " miroir" : "")}");
        return true;
    }

    /// <summary>
    /// <c>IMG:35CF</c> — cherche la place de la clé (élément, priorité) dans la
    /// liste triée de la tâche. Renvoie le prédécesseur, l'enregistrement
    /// atteint (0 en fin de liste) et si la clé y est exactement.
    /// </summary>
    private (int Prev, int Rec, bool Exact) FindRecordSlot(short element, sbyte prio)
    {
        var prev = 0;
        var rec = Memory.ReadWord(Context - 0x18);           // es:[bp-0x18]
        var garde = 0;
        while (rec != 0 && garde++ < 600)
        {
            if (!MaillonValide(rec))
                return (prev, 0, false);

            var e = (short)Memory.ReadWord(rec + 2);
            if (element < e || (element == e && prio < (sbyte)Memory.ReadByte(rec + 1)))
            {
                prev = rec;                                   // IMG:35E4
                rec = Memory.ReadWord(rec + 4);
                if (!MaillonValide(rec))
                    return (prev, 0, false);

                continue;
            }

            return (prev, rec, element == e && prio == (sbyte)Memory.ReadByte(rec + 1));
        }

        return (prev, 0, false);
    }

    /// <summary>
    /// <c>IMG:3AAE</c> — retire de la chaîne tous les enregistrements d'un
    /// élément, quelle que soit leur priorité.
    /// </summary>
    private int ViderElement(short element)
    {
        var n = 0;
        var prev = 0;
        var rec = Memory.ReadWord(Context - 0x18);
        while (rec != 0 && n < 600)
        {
            if (!MaillonValide(rec))
                break;

            var suivant = Memory.ReadWord(rec + 4);
            if (!MaillonValide(suivant))
                suivant = 0;

            if ((short)Memory.ReadWord(rec + 2) == element)
            {
                UnlinkRecord(prev, rec, element);
                n++;
            }
            else
            {
                prev = rec;
            }

            rec = suivant;
        }

        return n;
    }

    /// <summary><c>IMG:35AE</c> — l'enregistrement suivant, s'il porte la même clé.</summary>
    private (int Prev, int Rec, bool Same) NextSameKey(int rec, short element, sbyte prio)
    {
        var next = Memory.ReadWord(rec + 4);
        if (next == 0 || !MaillonValide(next))
            return (rec, 0, false);

        var same = (short)Memory.ReadWord(next + 2) == element
                   && (sbyte)Memory.ReadByte(next + 1) == prio;
        return (rec, next, same);
    }

    /// <summary>
    /// <c>IMG:3626</c> — prend un enregistrement de la liste libre, l'insère
    /// entre <paramref name="prev"/> et <paramref name="next"/> dans la liste
    /// triée de la tâche, puis en tête de la liste d'affichage de l'élément.
    /// </summary>
    private int AllocateRecord(int prev, int next, short element, sbyte prio)
    {
        var rec = _recordFreeHead;
        if (rec == 0)
        {
            AuditReservoir();
            return 0;
        }

        // Le maillon suivant de la LISTE LIBRE, contrôlé lui aussi : c'est par
        // là que le réservoir se perdait en entier. Un maillon aberrant termine
        // la liste au lieu de l'emmener ailleurs — on perd le reste de la
        // liste, pas la totalité, et on le sait.
        var apres = Memory.ReadWord(rec + 4);
        _recordFreeHead = MaillonValide(apres) ? apres : 0;
        _recordsPris++;
        if (_recordsPris - _recordsRendus > _recordsCrete)
            _recordsCrete = _recordsPris - _recordsRendus;

        for (var k = 0; k < RecordSize; k += 2)          // zone propre
            Memory.WriteWord(rec + k, 0);

        if (prev == 0)                                    // IMG:3638/3641
            Memory.WriteWord(Context - 0x18, (ushort)rec);
        else if (MaillonValide(prev))
            Memory.WriteWord(prev + 4, (ushort)rec);
        Memory.WriteWord(rec + 4, (ushort)(MaillonValide(next) ? next : 0));

        Memory.WriteWord(rec + 2, (ushort)element);       // IMG:3649
        Memory.WriteByte(rec + 1, (byte)prio);            // IMG:3654
        Memory.WriteByte(rec, 0xFF);                      // IMG:3657 — pas encore posé

        // IMG:365A — chainage en tete de la liste d'affichage de l'element.
        var node = Memory.ReadWord(_rootContext + element + 2);
        if (node != 0)
        {
            Memory.WriteWord(rec + 6, Memory.ReadWord(node + 6));
            Memory.WriteWord(node + 6, (ushort)rec);
        }

        return rec;
    }

    /// <summary>
    /// Résout un sprite depuis l'entrée de table d'une entité : l'entrée
    /// <c>(rel, extra)</c> mène au bloc, dont l'en-tête de <b>8 octets</b>
    /// précède les pixels.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Les mots <c>+2</c> et <c>+4</c> portent <b>largeur − 1</b> et
    /// <b>hauteur − 1</b> : le blitter borne le rectangle à
    /// <c>x .. x + [bloc+2]</c> inclus (<c>IMG:EB6F</c>) et compte
    /// <c>x2 − x1 + 1</c> pixels (<c>IMG:EC93</c>). Le pas d'une ligne source
    /// est <c>[bloc+2] + 1</c> (<c>IMG:ECB0</c> : <c>inc bx / mul bx</c>) et les
    /// pixels commencent à <c>+8</c> (<c>IMG:ECDE</c> : <c>add si, 8</c>).
    /// </para>
    /// <para>
    /// Le répartiteur du blitter (<c>IMG:EBE5</c>) donne sept formats. Le bit de
    /// poids fort du type distingue 4 et 8 bits par pixel ; le bit 1 distingue
    /// opaque et transparent ; <c>0x00</c>/<c>0x02</c> refont <c>sub si,2</c>
    /// après la mise en place commune, d'où leur en-tête de 6 octets.
    /// </para>
    /// <list type="table">
    ///   <item><term>0x00</term><description>4 bits, 0 transparent, base 0, en-tête 6 (<c>IMG:EEA1</c>)</description></item>
    ///   <item><term>0x02</term><description>4 bits, opaque, base 0, en-tête 6 (<c>IMG:EF74</c>)</description></item>
    ///   <item><term>0x10</term><description>4 bits, 0 transparent, base <c>[+6]</c> (<c>IMG:EEC3</c>)</description></item>
    ///   <item><term>0x12</term><description>4 bits, opaque, base <c>[+6]</c> (<c>IMG:EF96</c>)</description></item>
    ///   <item><term>0x14</term><description>8 bits, 0 transparent (<c>IMG:EDF2</c>)</description></item>
    ///   <item><term>0x16</term><description>8 bits, opaque (<c>IMG:EE70</c>, un simple <c>rep movsb</c>)</description></item>
    ///   <item><term>0x01</term><description>rectangle plein de la couleur <c>[+1]</c> (<c>IMG:F032</c>)</description></item>
    /// </list>
    /// </remarks>
    public Sprite? ResolveSprite(int entryAddr)
    {
        if (entryAddr <= 0 || entryAddr + 4 > Memory.Size)
            return null;

        return SpriteDuBloc(BlockOf(entryAddr));
    }

    /// <summary>
    /// Le même décodage, mais depuis l'adresse du <b>bloc</b> et non de son
    /// entrée de table.
    /// </summary>
    /// <remarks>
    /// La distinction compte : <c>IMG:3A4A</c> rend une entrée, <c>IMG:39F5</c>
    /// rend le bloc qu'elle désigne, et les deux circulent dans le moteur.
    /// L'enregistrement d'affichage retient l'<b>entrée</b> — le bloc est
    /// résolu à chaque image, ce qui laisse le tas se compacter dessous. Le
    /// curseur de souris, lui, retient le <b>bloc</b> (<c>ss:[0CB4]</c>, posé
    /// par <c>IMG:0667D</c>) : il ne bouge pas d'une image à l'autre.
    /// </remarks>
    public Sprite? SpriteDuBloc(int block)
    {
        if (block + 8 > Memory.Size || block < 0)
            return null;

        var type = Memory.ReadByte(block);
        var w = Memory.ReadWord(block + 2) + 1;
        var h = Memory.ReadWord(block + 4) + 1;
        if (w > 320 || h > 200)
            return null;

        // Le type 0x00 etant legitime, un enregistrement qui pointe sur de la
        // memoire nulle donnerait un sprite 1x1 valide au lieu de rien : un
        // enregistrement perime se tairait au lieu de se signaler.
        if (type == 0 && w == 1 && h == 1)
            return null;

        return type switch
        {
            0x01 => new Sprite(0, w, h, 0, 0, true, Memory.ReadByte(block + 1)),
            0x00 => new Sprite(block + 6, w, h, 4, 0, false, 0),
            0x02 => new Sprite(block + 6, w, h, 4, 0, true, 0),
            0x10 => new Sprite(block + 8, w, h, 4, Memory.ReadByte(block + 6), false, 0),
            0x12 => new Sprite(block + 8, w, h, 4, Memory.ReadByte(block + 6), true, 0),
            0x14 => new Sprite(block + 8, w, h, 8, 0, false, 0),
            0x16 => new Sprite(block + 8, w, h, 8, 0, true, 0),
            _ => null,
        };
    }

    /// <summary>
    /// Un bloc graphique résolu. <paramref name="Bits"/> vaut 0 pour un
    /// rectangle plein de la couleur <paramref name="Fill"/>, 4 ou 8 sinon.
    /// </summary>
    public readonly record struct Sprite(
        int Pixels, int Width, int Height, int Bits, byte Base, bool Opaque, byte Fill);

    /// <summary>Un sprite prêt à être tracé : bloc, coin haut-gauche, ordre.</summary>
    /// <remarks>
    /// Trois clés de tri, pas une : <paramref name="Depth"/> (<c>enr.+0x10</c>),
    /// <paramref name="Ordre"/> (<c>enr.+0x20</c>, que <c>cordspr</c> pose) et
    /// <paramref name="Priority"/> (<c>enr.+1</c>). <c>IMG:4298</c>, <c>42A2</c>
    /// et <c>42A9</c> les compare dans cet ordre, toutes trois en signé.
    /// </remarks>
    public readonly record struct Blit(
        Sprite Sprite, int X, int Y, bool Mirror, short Depth, sbyte Ordre, sbyte Priority);

    /// <summary>
    /// La liste d'affichage : chaque élément visible, ses enregistrements
    /// projetés à l'écran, dans l'ordre de tracé.
    /// </summary>
    /// <remarks>
    /// La boucle d'origine (<c>IMG:3F83</c>/<c>IMG:4443</c>) parcourt la chaîne
    /// <c>+6</c> du nœud de l'élément, déjà triée par la passe de mise à jour
    /// (<c>IMG:4278</c> : profondeur, puis <c>+0x20</c>, puis priorité). Cette
    /// passe n'est pas portée ; on trie ici sur les mêmes clés — même ordre,
    /// calculé au tracé.
    /// </remarks>
    public IReadOnlyList<Blit> DisplayList()
    {
        var list = new List<Blit>();
        foreach (var id in ElementIds)
        {
            var elem = _rootContext + id;

            // IMG:444A — un élément défini mais pas encore montré porte le bit
            // 0x40 ; op_4E l'efface. Les autres sont sautés.
            if ((Memory.ReadByte(elem) & 0x40) != 0)
            {
                _elemCaches++;
                continue;
            }

            var node = Memory.ReadWord(elem + 2);
            if (node == 0)
                continue;

            var guard = 0;
            for (var rec = Memory.ReadWord(node + 6); rec != 0 && guard++ < 600;
                 rec = Memory.ReadWord(rec + 6))
            {
                if (Project(elem, rec) is { } blit)
                    list.Add(blit);
                else
                    _recSansLutin++;                      // sprite irresoluble
            }
        }

        // IMG:4278 est une insertion triée dans la chaîne +6, sur trois clés :
        // profondeur, puis enr.[+0x20], puis priorité. Le sens compte : à
        // IMG:04298 un `jl` fait AVANCER et un `jg` fait INSÉRER, donc la
        // chaîne est en ordre DÉCROISSANT et le tracé la parcourt de la tête à
        // la queue — le lointain d'abord, le proche par-dessus. Trier en ordre
        // croissant peignait le fond en dernier : les huit lignes de générique
        // de la présentation existaient bien, à la profondeur 50, mais le décor
        // à la profondeur 100 les recouvrait.
        //
        // Le tri doit aussi être STABLE : à clés égales l'ordre d'origine est
        // celui de la chaîne, et `List.Sort` ne le préserve pas.
        //
        // Le terme du milieu est [+0x20], que `cordspr` pose sur la tâche et que
        // IMG:3510 recopie dans l'enregistrement à sa naissance. Le mécanisme
        // est là de bout en bout, mais il ne sert encore à rien : `cordspr`
        // n'est franchi qu'une fois en 15,4 millions de pas, et les 152 blocs
        // de la liste portent tous un ordre nul. La clé est lue dans le
        // binaire, pas vérifiée par l'exécution.
        //
        // Une nuance d'origine reste hors de portée de ce tri-là : à trois clés
        // égales, IMG:42AD regarde si l'enregistrement est NEUF (état 0xFF) —
        // s'il l'est il passe devant, sinon il passe derrière. Nous rangeons la
        // chaîne au tracé plutôt qu'à l'insertion, et un tri stable met tout le
        // monde dans l'ordre de la chaîne. La différence ne se voit qu'entre
        // deux sprites de mêmes profondeur, ordre et priorité.
        // La chaîne est DÉJÀ rangée : `PlacerEnregistrements` l'a fait à
        // l'insertion, comme IMG:4278. On ne trie plus au tracé.
        //
        // Deux compteurs pour le dire : `ExAequoTri` compte les égalités sur
        // les trois clés — le seul endroit où la règle de IMG:42AD change
        // quelque chose — et `DesordreTri` compte les paires où la chaîne
        // contredit l'ordre décroissant. Le second doit rester à ZÉRO ; s'il
        // monte, l'insertion est fausse.
        if (!TriALInsertion)
            list = list.OrderByDescending(b => b.Depth)
                       .ThenByDescending(b => b.Ordre)
                       .ThenByDescending(b => b.Priority)
                       .ToList();

        for (var k = 1; k < list.Count; k++)
        {
            var (a, b) = (list[k - 1], list[k]);
            var cle = a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth)
                    : a.Ordre != b.Ordre ? a.Ordre.CompareTo(b.Ordre)
                    : a.Priority.CompareTo(b.Priority);
            if (cle == 0)
                ExAequoTri++;
            else if (cle < 0)
                DesordreTri++;
        }

        return list;
    }

    /// <summary>
    /// Paires voisines de la liste d'affichage où la chaîne contredit l'ordre
    /// décroissant. Doit rester à zéro : c'est le contrôle de
    /// <see cref="InsererTrie"/>.
    /// </summary>
    public long DesordreTri { get; private set; }

    /// <summary>
    /// Chaînes d'affichage trouvées bouclées — un maillon qui se pointe
    /// lui-même, ou deux qui se pointent l'un l'autre. Le second interprète
    /// porte le même contrôle, ce qui dit assez que le cas se produit.
    /// </summary>
    public long ChainesCassees { get; private set; }

    private void NoterChaineCassee() => ChainesCassees++;

    /// <summary>
    /// Combien de fois deux blocs consécutifs de la liste d'affichage ont eu
    /// les trois clés de tri égales — le seul cas où la règle de stabilité de
    /// <c>IMG:42AD</c> (neuf devant, recyclé derrière) change quelque chose.
    /// </summary>
    public long ExAequoTri { get; private set; }

    /// <summary>
    /// <c>IMG:36E1</c> — projette un enregistrement dans le repère de son
    /// élément, puis <c>IMG:390F</c> centre le sprite sur le point obtenu.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La position de l'enregistrement (<c>+0x16/+0x18/+0x1A</c>) est prise
    /// relativement à celle de l'élément (mêmes champs), transformée, mise à
    /// l'échelle par <c>élément[0x1C]</c> puis décalée de l'origine écran
    /// <c>élément[0x0A]/[0x0C]</c>. Enfin <c>IMG:390F</c> retranche la
    /// demi-largeur et la demi-hauteur du bloc : <b>le sprite est centré</b> sur
    /// le point projeté, il n'y est pas posé par son coin.
    /// </para>
    /// <para>
    /// Deux transformations existent. Quand <c>élément[1]</c> est positif
    /// (<c>IMG:3955</c> saute en <c>IMG:3943</c>) c'est la simple :
    /// <c>x' = x</c>, <c>y' = k·y − z</c> avec <c>k = élément[0x24]</c>, la
    /// profondeur valant <c>y</c> — le repère est celui d'un décor vu de face,
    /// <c>z</c> comptant vers le haut. Sinon c'est la matrice 3×3 rangée en
    /// <c>élément[0x20..0x28]</c>. La division perspective (<c>IMG:3752</c>) ne
    /// s'applique que si <c>élément[0x1D]</c> est positif ; l'écran-titre comme
    /// la vue 3D la désactivent par <c>-1</c>, elle n'est pas portée.
    /// </para>
    /// </remarks>
    private Blit? Project(int elem, int rec)
    {
        if (ResolveSprite(Memory.ReadFarPointer(rec + 0x12)) is not { } sprite)
            return null;

        var (sx, sy, depth) = Projeter(elem, rec);

        // IMG:390F — le centrage retranche la moitie des mots du bloc, donc de
        // (largeur-1)/2 et (hauteur-1)/2, pas de la moitie de la taille reelle.
        return new Blit(sprite,
            sx - (sprite.Width - 1) / 2, sy - (sprite.Height - 1) / 2,
            Memory.ReadByte(rec + 0x23) != 0,
            (short)depth,
            (sbyte)Memory.ReadByte(rec + 0x20),
            (sbyte)Memory.ReadByte(rec + 1));
    }

    /// <summary>
    /// <c>IMG:36E1</c> — la géométrie seule : abscisse, ordonnée et
    /// PROFONDEUR d'un enregistrement dans le repère de son élément. La passe
    /// de mise à jour en a besoin sans le lutin, pour ranger la chaîne.
    /// </summary>
    private (int X, int Y, int Depth) Projeter(int elem, int rec)
    {
        short Rel(int off) =>
            (short)(Memory.ReadWord(rec + off) - Memory.ReadWord(elem + off));

        var x = Rel(0x16);                                // IMG:36FE
        var y = Rel(0x18);
        var z = Rel(0x1A);

        int sx, sy, depth;
        if ((sbyte)Memory.ReadByte(elem + 1) < 0)
        {
            sbyte M(int o) => (sbyte)Memory.ReadByte(elem + o);   // IMG:396E
            sx = M(0x20) * x + M(0x21) * y + M(0x22) * z;
            sy = M(0x23) * x + M(0x24) * y + M(0x25) * z;
            depth = M(0x26) * x + M(0x27) * y + M(0x28) * z;
        }
        else
        {
            sx = x;                                       // IMG:3943
            sy = (sbyte)Memory.ReadByte(elem + 0x24) * y - z;
            depth = y;
        }

        var shift = (sbyte)Memory.ReadByte(elem + 0x1C);  // IMG:37F5
        if (shift > 0)
        {
            sx >>= shift;
            sy >>= shift;
        }

        sx += (short)Memory.ReadWord(elem + 0x0A);        // IMG:3803
        sy += (short)Memory.ReadWord(elem + 0x0C);
        return (sx, sy, depth);
    }

    /// <summary>Les éléments définis par <c>op_46</c>, avec leur nœud d'affichage.</summary>
    public IEnumerable<(int Id, bool Visible, short X, short Y, short X2, short Y2)> VisibleElements()
    {
        foreach (var id in ElementIds)
        {
            var v = _rootContext + id;
            var flags = Memory.ReadByte(v);
            var node = Memory.ReadWord(v + 2);
            if (node == 0)
                continue;

            yield return (id, (flags & 0x80) != 0,
                (short)Memory.ReadWord(node + 0x0C), (short)Memory.ReadWord(node + 0x0E),
                (short)Memory.ReadWord(node + 0x16), (short)Memory.ReadWord(node + 0x18));
        }
    }

    /// <summary>Diagnostic : les tâches vivantes, leur état, leur compteur et leur bloc.</summary>
    /// <remarks>
    /// Le BLOC est ce qui compte quand la zone des tâches sature : le contexte
    /// seul ne dit pas combien de place la tâche occupe, et la somme des blocs
    /// vivants est la seule chose à comparer aux 23 ko qui séparent la table
    /// d'objets du réservoir d'enregistrements.
    /// </remarks>
    public IEnumerable<(int Entry, int Context, bool Awake, int Pc, int Records, int Taille)> Tasks()
    {
        for (var e = 0; ;)
        {
            var ctx = Memory.ReadWord(Layout.ObjectTableOffset + e);
            if (ctx != 0)
            {
                var n = 0;
                for (var r = Memory.ReadWord(ctx - 0x18); r != 0 && n < 600;
                     r = Memory.ReadWord(r + 4))
                    n++;
                yield return (e, ctx, Memory.ReadByte(ctx - 4) != 0,
                    Memory.ReadFarPointer(ctx - 8), n,
                    _blocDuContexte.TryGetValue(ctx, out var b) ? b.Fin - b.Debut : 0);
            }

            e = Memory.ReadWord(Layout.ObjectTableOffset + e + 4);
            if (e == 0)
                yield break;
        }
    }

    /// <summary>Diagnostic : l'état de chaque élément et de sa chaîne d'affichage.</summary>
    public IEnumerable<(int Id, byte Flags, int Node, int Chain, int Drawable)> ElementsState()
    {
        foreach (var id in ElementIds)
        {
            var elem = _rootContext + id;
            var node = Memory.ReadWord(elem + 2);
            int chaine = 0, tracables = 0;
            for (var rec = node == 0 ? 0 : Memory.ReadWord(node + 6);
                 rec != 0 && chaine < 600;
                 rec = Memory.ReadWord(rec + 6))
            {
                chaine++;
                if (ResolveSprite(Memory.ReadFarPointer(rec + 0x12)) is not null)
                    tracables++;
            }

            yield return (id, Memory.ReadByte(elem), node, chaine, tracables);
        }
    }

    /// <summary>
    /// Diagnostic : les enregistrements que <see cref="ResolveSprite"/> refuse.
    /// </summary>
    /// <remarks>
    /// Un enregistrement de la chaîne d'un élément qui ne donne pas de sprite
    /// ne se voit pas — et rien ne le signale, puisque le tracé se contente de
    /// le sauter. C'est la différence entre « l'entité n'a pas été créée » et
    /// « elle l'a été mais on ne sait pas la dessiner », que seul ce relevé
    /// distingue. Il rend, par enregistrement muet, l'entrée qu'il vise, le
    /// bloc qu'elle désigne et le premier octet de ce bloc — son type.
    /// </remarks>
    public IEnumerable<(int Element, int Rec, int Entry, int Block, int Type)> RecordsMuets()
    {
        foreach (var id in ElementIds)
        {
            var elem = _rootContext + id;
            var node = Memory.ReadWord(elem + 2);
            var garde = 0;
            for (var rec = node == 0 ? 0 : Memory.ReadWord(node + 6);
                 rec != 0 && garde++ < 600;
                 rec = Memory.ReadWord(rec + 6))
            {
                var entree = Memory.ReadFarPointer(rec + 0x12);
                if (ResolveSprite(entree) is not null)
                    continue;

                var bloc = entree > 0 && entree + 4 <= Memory.Size ? BlockOf(entree) : -1;
                var type = bloc >= 0 && bloc + 8 <= Memory.Size ? Memory.ReadByte(bloc) : -1;
                yield return (id, rec, entree, bloc, type);
            }
        }
    }

    /// <summary>Identifiants d'éléments définis, dans l'ordre de définition.</summary>
    /// <summary>Les drapeaux de chaque élément, pour l'observation.</summary>
    public string DecrireElements()
    {
        var parts = new List<string>();
        foreach (var id in ElementIds)
        {
            var elem = _rootContext + id;
            parts.Add($"el{id:X}:etat{Memory.ReadByte(elem):X2}/num{Memory.ReadByte(elem + 1):X2}"
                      + $"@({(short)Memory.ReadWord(elem + 0x0E)},{(short)Memory.ReadWord(elem + 0x10)})"
                      + $"{(short)Memory.ReadWord(elem + 0x12)}x{(short)Memory.ReadWord(elem + 0x14)}");
        }

        return string.Join(" ", parts);
    }

    private long _recSansLutin, _elemCaches, _recElementInconnu;

    /// <summary>
    /// <c>ISHAR_SAC=1</c> — une ligne par tic : la souris, la taille de la liste
    /// d'affichage, et QUI a pose une entite pendant ce tic.
    /// </summary>
    /// <remarks>
    /// Un objet porte qui ne suit plus la souris ne peut avoir que deux causes :
    /// la tache qui le tient ne tourne plus, ou elle tourne sans le REPOSER.
    /// Rien d'autre a l'ecran ne les separe, et une seule ligne par tic tranche.
    /// </remarks>
    public readonly bool JournalSac =
        Environment.GetEnvironmentVariable("ISHAR_SAC") is "1" or "2";

    /// <summary>
    /// <c>ISHAR_SAC=2</c> — en plus du releve par tic, dicte les instructions
    /// des trois tics qui SUIVENT le masquage du pointeur.
    /// </summary>
    /// <remarks>
    /// Le clic sur un objet au sol se termine toujours par un `cmousoff` : c'est
    /// le seul repere fiable pour declencher un enregistrement, et il evite de
    /// demander une trace de cinquante megaoctets pour en lire deux cents pas.
    /// </remarks>
    private readonly bool _sacDetaille =
        Environment.GetEnvironmentVariable("ISHAR_SAC") == "2";

    private int _sacFenetre = -1;
    private int _sacLignes;

    /// <summary>
    /// La derniere tache a avoir pose une entite. C'est elle qui tient l'objet
    /// ramasse, et c'est la seule qu'il vaille la peine de dicter : tout dicter
    /// remplit le plafond avec le decor et coupe la tache utile en plein vol.
    /// </summary>
    private int _derniereTachePose;

    private readonly Dictionary<int, int> _posesDuTic = [];

    /// <summary>Le releve du tic, puis remise a zero.</summary>
    public string ReleveSac(int blits)
    {
        var qui = _posesDuTic.Count == 0
            ? "AUCUNE POSE"
            : string.Join(" ", _posesDuTic.Select(e => $"{e.Key:X5}x{e.Value}"));
        _posesDuTic.Clear();
        // La position de la tache qui tient l'objet, et celle de SES
        // enregistrements. Si la premiere avance et pas la seconde, la
        // translation de IMG:3C97 ne s'applique pas — c'est le seul releve qui
        // le dise sans ambiguite.
        var suivi = "";
        if (_derniereTachePose != 0)
        {
            var t = _derniereTachePose;
            var enr = new List<string>();
            var garde = 0;
            for (var rec = Memory.ReadWord(t - 0x18); rec != 0 && garde++ < 8;
                 rec = Memory.ReadWord(rec + 4))
            {
                if (!MaillonValide(rec))
                    break;
                enr.Add($"{rec:X5}@({(short)Memory.ReadWord(rec + 0x16)},"
                        + $"{(short)Memory.ReadWord(rec + 0x1A)})");
            }

            suivi = $" | tache {t:X5} en ({(short)Memory.ReadWord(t)},"
                    + $"{(short)Memory.ReadWord(t + 4)}) enr "
                    + (enr.Count == 0 ? "aucun" : string.Join(",", enr))
                    + $" | suivies {_entitesSuivies}";
        }

        return $"SAC tic {Tick} : souris ({MouseX},{MouseY}) b{MouseButtons} "
               + $"blits {blits} pointeur "
               + (PointeurVisible ? PointeurBloc?.ToString("X5") ?? "vu" : "cache")
               + $" | poses : {qui}" + suivi;
    }
    private short _dernierElementInconnu = short.MinValue;

    /// <summary>
    /// Ce que le trace JETTE : enregistrements dont le lutin ne se resout pas,
    /// et elements masques. Un objet present dans la chaine mais absent de
    /// l'ecran se voit ici, et nulle part ailleurs.
    /// </summary>
    public (long SansLutin, long ElementsCaches, long ElementInconnu) Rejets =>
        (_recSansLutin, _elemCaches, _recElementInconnu);

    public List<int> ElementIds { get; } = [];

    /// <summary>
    /// <c>IMG:6B5C</c> — résout le contexte d'un autre objet : la variable locale
    /// au premier mot contient l'offset de son entrée dans la table d'objets.
    /// </summary>
    private int CrossContext(ref int p)
    {
        var local = (short)Memory.ReadWord(p);
        p += 2;
        var entry = Memory.ReadWord(Context + local);
        return Memory.ReadWord(Layout.ObjectTableOffset + entry);
    }

    /// <summary>Levée par le mode <c>3A</c> : sortie de la boucle d'évaluation.</summary>
    /// <summary>
    /// Levée par le mode <c>3A</c> (<c>IMG:7156</c>). Son <c>add sp,2 / ret</c>
    /// saute un niveau de retour : quand elle sort d'une boucle de séquence
    /// (mode <c>38</c>) elle la termine ; quand elle arrive en tête d'opérande,
    /// elle rend la main <b>à la boucle d'interprétation</b>, abandonnant
    /// l'opcode en cours. <see cref="Position"/> porte le compteur de programme
    /// atteint, où l'exécution reprend.
    /// </summary>
    private sealed class OperandEscape(int position) : Exception
    {
        public int Position { get; } = position;
    }

    /// <summary>
    /// <c>IMG:6D7B</c> — le générateur : graine × <c>0x7AB7</c> + <c>0xF881</c>,
    /// résultat = mot haut de graine × valeur, soit un tirage dans [0, valeur).
    /// </summary>
    private short NextRandom(short range)
    {
        _seed = (ushort)(_seed * 0x7AB7 + 0xF881);
        return (short)((_seed * (ushort)range) >> 16);
    }
}

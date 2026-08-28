using Ishar.Vm;
using SDL3;

namespace Ishar;

/// <summary>
/// La fenêtre du jeu : fait tourner la machine virtuelle au rythme des tics et
/// affiche son état sur un canevas 320×200 mis à l'échelle.
/// </summary>
/// <remarks>
/// <para>
/// Le blitter du pilote (<c>IMG:EB18</c>, appelé par <c>lcall 0E97:08</c>)
/// n'est pas porté tel quel : il travaille par fenêtres sales, alors que la vue
/// repeint la liste d'affichage entière à chaque image. Le résultat est le
/// même — l'écran n'est jamais effacé, et l'ordre de tracé est celui du tri
/// d'origine — mais ce qui manque est l'effacement <b>sélectif</b> d'une entité
/// qui meurt (<c>ferase</c>). Le clavier alimente <c>LastKey</c> comme
/// l'INT 09h alimente <c>cs:[0x318]</c>.
/// </para>
/// </remarks>
public sealed class IsharView : IDisposable
{
    private const int GameW = 320;
    private const int GameH = 200;

    private readonly Machine _machine;
    private IntPtr _window;
    private IntPtr _renderer;
    private IntPtr _texture;
    private bool _running;
    private bool _hud;                  // F1 : l'etat de la machine sur l'image
    private int _ticks;
    private int _dernierCliche = -1;
    /// <summary>
    /// Le tampon d'écran, en <b>indices de palette</b> — comme la mémoire vidéo
    /// du mode 13h. Ce n'est pas un détail de représentation : le DAC résout la
    /// couleur au balayage, donc un changement de palette repeint aussitôt
    /// <b>tout</b> ce qui est déjà affiché, y compris les pixels que personne ne
    /// retrace. C'est la condition pour que les fondus (`ctoblack`,
    /// `ctopalet`) agissent un jour sur l'image entière, et pour qu'un tampon
    /// persistant reste juste quand la palette change.
    /// </summary>
    private readonly byte[] _frame = new byte[GameW * GameH];

    /// <summary>Le même écran, résolu en couleurs, pour la texture SDL.</summary>
    private readonly uint[] _rgb = new uint[GameW * GameH];

    private readonly string? _shotDir;
    private readonly int _shotStep = 1;
    private readonly bool _capped;

    /// <summary>
    /// <c>ISHAR_AUTOKEY=tic[:caractère[:modificateurs]]</c> — la touche à
    /// enfoncer, et l'état des touches de modification pendant qu'elle l'est.
    /// </summary>
    /// <remarks>
    /// Le livret (ERGONOMIE) donne au clavier de quoi tout piloter :
    /// <c>CTRL</c> + pavé numérique <c>1</c>..<c>6</c> pour les six
    /// déplacements, <c>CTRL+7</c> pour le panneau tactique, <c>CTRL+9</c> pour
    /// la sauvegarde, <c>F1</c>..<c>F10</c> pour les <c>ACTION</c>/<c>ATTACK</c>
    /// des cinq personnages. Rien de tout cela n'est atteignable sans les
    /// modificateurs : <see cref="Clavier.Enfoncer"/> ne renseigne que la
    /// touche, et le mode <c>oshiftkey</c> lit <see cref="Clavier.Modificateurs"/>,
    /// que seule une vraie frappe SDL posait jusqu'ici.
    /// Les drapeaux sont ceux d'<c>INT 16h AH=02h</c> : <c>0x01</c> SHIFT droit,
    /// <c>0x02</c> SHIFT gauche, <c>0x04</c> CTRL, <c>0x08</c> ALT.
    /// </remarks>
    private readonly Dictionary<int, (byte Code, byte Mod)> _autoKeys = [];

    /// <summary>
    /// <c>ISHAR_CLIC=x,y[,bouton]:debut[,pas]</c> — pose la souris et enfonce
    /// son bouton, deux tics durant, a partir du tic <c>debut</c> puis tous les
    /// <c>pas</c> tics. Sans souris, l'interface d'exploration d'Ishar est
    /// inerte : ni le clavier ni <c>--boot</c> n'y font marcher le groupe, donc
    /// la famille du contact (<c>IMG:4BDD</c>) ne se franchit que par ici.
    /// </summary>
    private readonly (int X, int Y, int Bouton, int Debut, int Pas)? _clic;

    /// <summary>
    /// <c>ISHAR_CLICS=tic:x:y[:bouton][,…]</c> — un SCÉNARIO d'entrées souris.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>ISHAR_CLIC</c> ne sait poser qu'un point et le marteler. Pour jouer,
    /// il faut une suite : amener la souris quelque part, la laisser, appuyer,
    /// relâcher, aller ailleurs. Chaque entrée pose l'état à partir de son tic
    /// et jusqu'au tic suivant du scénario ; un bouton à zéro relâche.
    /// </para>
    /// <para>
    /// Une partie ne se rejoue pas à la main : c'est le seul moyen de reprendre
    /// exactement la même séquence après un changement de code.
    /// </para>
    /// </remarks>
    private readonly List<(int Tic, int X, int Y, int Bouton)> _clics = [];

    private SortieAudio? _audio;

    /// <summary>
    /// L'étape en cours de la boucle d'image, pour le chien de garde.
    /// </summary>
    /// <remarks>
    /// Un jeu qui se fige ne dit rien de lui-même : le processus brûle du
    /// temps, aucune image ne sort, et sans repère on ne sait même pas si
    /// c'est la machine virtuelle ou le tracé. Ce mot-là, relu par un fil de
    /// garde, suffit à trancher.
    /// </remarks>
    private volatile string _etape = "demarrage";

    private bool _gelEcrit;

    /// <summary>
    /// <c>ISHAR_PILOTE=&lt;rép&gt;</c> — pilotage pas à pas par deux tubes nommés.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>ISHAR_AUTOKEY</c> et <c>ISHAR_CLICS</c> figent la séquence AU
    /// LANCEMENT : aucune décision ne peut se prendre sur ce que l'écran vient
    /// de montrer, et un joueur qui ne regarde pas martèle « avancer » contre
    /// une haie. Ici le jeu lit ses ordres dans <c>&lt;rép&gt;/ordres</c> et
    /// répond dans <c>&lt;rép&gt;/etat</c>, une ligne par ordre :
    /// </para>
    /// <code>
    /// touche 0x38 [modificateurs] [delai]   -> enfoncée deux tics, « fait tic=N »
    /// attends N                              -> N tics plus tard, « fait tic=N »
    /// souris x y [bouton]                    -> le curseur posé, enfoncé, « fait tic=N »
    /// capture /chemin.ppm                    -> la planche écrite, « fait tic=N »
    /// textes /chemin.txt                     -> ce que le jeu a IMPRIMÉ, « fait tic=N »
    /// fin                                    -> le jeu s'arrête
    /// </code>
    /// <para>
    /// <c>textes</c> rend les chaînes d'<c>op_B9</c> parues depuis le dernier
    /// appel — le curseur est tenu ICI (<see cref="_piloteTextes"/>), pas
    /// envoyé par le pilote, et <see cref="Machine.Texts"/> n'est ni vidée ni
    /// plafonnée : le relevé de fin de course l'imprime en entier, et un
    /// plafond décalerait un indice absolu sans rien dire. C'est par là qu'un
    /// joueur lit les dialogues et les menus sans reconnaître de caractères.
    /// </para>
    /// <para>
    /// Chaque ordre reçoit exactement UNE réponse : le pilote et le jeu
    /// avancent au pas, sans course. L'ouverture d'un tube nommé bloque
    /// jusqu'à l'autre bout — les deux côtés ouvrent <c>ordres</c> puis
    /// <c>etat</c>, dans cet ordre, sans quoi chacun attendrait l'autre.
    /// </para>
    /// </remarks>
    private readonly string? _piloteDir = Environment.GetEnvironmentVariable("ISHAR_PILOTE");
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _piloteOrdres = new();
    private StreamWriter? _piloteEtat;
    private byte _piloteCar;
    private int _piloteRelache = -1, _piloteReponse = -1;
    private bool _piloteClic;
    private string? _piloteCapture;

    /// <summary>Le rang de la première chaîne que « textes » n'a pas encore rendue.</summary>
    private int _piloteTextes;

    /// <summary>Tours de boucle passés à attendre un ordre — pour le chien de garde.</summary>
    private int _attentes;

    /// <summary><c>ISHAR_POSITION=N</c> — relève la position du groupe tous les N tics.</summary>
    private readonly int _position =
        int.TryParse(Environment.GetEnvironmentVariable("ISHAR_POSITION"), out var _p) ? _p : 0;

    /// <summary><c>ISHAR_EFFACE=1</c> — voir <see cref="Render"/>.</summary>
    private readonly bool _efface =
        Environment.GetEnvironmentVariable("ISHAR_EFFACE") == "1";

    /// <summary>
    /// <c>ISHAR_SONDE=N</c> — un releve tous les N tics : taille de la liste
    /// d'affichage, longueur de la liste libre, enregistrements tenus, maillons
    /// aberrants.
    /// </summary>
    /// <remarks>
    /// Les instruments existants disent QUE le reservoir est mort ; celui-ci
    /// dit ce que l'ECRAN en subit, en mettant les deux sur la meme ligne. Le
    /// releve « blits 152 → 76, libres 346 → 1 » au meme tic est ce qui relie
    /// la corruption du tas (§AO) a l'image figee que Julien photographie.
    /// </remarks>
    /// <summary><c>ISHAR_DUMP_TIC=N</c> — vide la liste d'affichage du tic N.</summary>
    private readonly int _dumpTic =
        int.TryParse(Environment.GetEnvironmentVariable("ISHAR_DUMP_TIC"), out var dt) ? dt : 0;

    /// <summary><c>ISHAR_DUMP_LUTIN=XXXXX</c> — ne vide que ce lutin-la.</summary>
    private readonly string? _dumpLutin =
        Environment.GetEnvironmentVariable("ISHAR_DUMP_LUTIN") is { Length: > 0 } dl ? dl : null;

    private readonly int _sonde =
        int.TryParse(Environment.GetEnvironmentVariable("ISHAR_SONDE"), out var sn) ? sn : 0;

    public IsharView(Machine machine, bool capped = false)
    {
        _machine = machine;
        _capped = capped;
        // ISHAR_AUTOKEY=tic[:code],… — voir Program.cs : le code est celui que
        // le jeu reçoit, pas un code d'analyse.
        if (Environment.GetEnvironmentVariable("ISHAR_AUTOKEY") is { Length: > 0 } touches)
            foreach (var t in touches.Split(','))
            {
                var champs = t.Split(':');
                if (!int.TryParse(champs[0], out var tic))
                    continue;
                static byte Lire(string v) =>
                    (byte)Convert.ToInt32(v, v.StartsWith("0x") ? 16 : 10);

                _autoKeys[tic] = (champs.Length > 1 ? Lire(champs[1]) : (byte)0x0D,
                                  champs.Length > 2 ? Lire(champs[2]) : (byte)0);
            }

        if (Environment.GetEnvironmentVariable("ISHAR_SOURIS") is { Length: > 0 } sm)
        {
            var n = sm.Split(',');
            if (n.Length >= 2 && int.TryParse(n[0], out var sx) && int.TryParse(n[1], out var sy))
                _souris = (sx, sy,
                    n.Length > 2 && int.TryParse(n[2], out var vx) ? vx : 0,
                    n.Length > 3 && int.TryParse(n[3], out var vy) ? vy : 0);
        }

        if (Environment.GetEnvironmentVariable("ISHAR_CLIC") is { Length: > 0 } cl)
        {
            var deuxParts = cl.Split(':');
            var ou = deuxParts[0].Split(',');
            var quand = deuxParts.Length > 1 ? deuxParts[1].Split(',') : ["1"];
            if (ou.Length >= 2 && int.TryParse(ou[0], out var cx) && int.TryParse(ou[1], out var cy))
                _clic = (cx, cy,
                    ou.Length > 2 && int.TryParse(ou[2], out var cb) ? cb : 1,
                    int.TryParse(quand[0], out var cd) ? cd : 1,
                    quand.Length > 1 && int.TryParse(quand[1], out var cp) && cp > 0 ? cp : 1);
        }

        if (Environment.GetEnvironmentVariable("ISHAR_CLICS") is { Length: > 0 } sc)
        {
            foreach (var e in sc.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var c = e.Split(':');
                if (c.Length >= 3 && int.TryParse(c[0], out var t)
                                  && int.TryParse(c[1], out var x)
                                  && int.TryParse(c[2], out var y))
                    _clics.Add((t, x, y,
                        c.Length > 3 && int.TryParse(c[3], out var b) ? b : 0));
            }

            _clics.Sort((a, b) => a.Tic.CompareTo(b.Tic));
        }

        if (Environment.GetEnvironmentVariable("ISHAR_SHOTS") is not { Length: > 0 } spec)
            return;

        var parts = spec.Split(':');
        _shotDir = parts[0];
        if (parts.Length > 1 && int.TryParse(parts[1], out var pas) && pas > 0)
            _shotStep = pas;
        Directory.CreateDirectory(_shotDir);
    }

    /// <summary>Initialise SDL, la fenêtre et la texture 320×200.</summary>
    public bool Init()
    {
        SDL.SetAppMetadata("Ishar", "0.1", "com.example.ishar");
        if (!SDL.Init(SDL.InitFlags.Video))
            return Fail("SDL.Init");

        if (!SDL.CreateWindowAndRenderer("Ishar — machine virtuelle", GameW * 4, GameH * 4,
                SDL.WindowFlags.Resizable, out _window, out _renderer))
            return Fail("SDL.CreateWindowAndRenderer");

        // Sans synchronisation verticale quand la duree est bornee : les
        // captures automatiques ne doivent pas prendre le temps reel.
        SDL.SetRenderVSync(_renderer, _capped ? 0 : 1);
        SDL.SetRenderLogicalPresentation(_renderer, GameW, GameH,
            SDL.RendererLogicalPresentation.Letterbox);

        // Le curseur de l'hote s'efface : le jeu dessine le sien.
        //
        // Sur la machine d'origine il n'y en a qu'UN — le pilote INT 33h pose
        // ss:[0CB4] dans la memoire video, et rien d'autre ne flotte au-dessus.
        // Laisser celui du bureau par-dessus en met deux a l'ecran, decales
        // l'un de l'autre par le letterbox et la mise a l'echelle, et c'est
        // celui du bureau qu'on suit des yeux — donc on vise faux.
        //
        // ISHAR_CURSEUR_HOTE=1 le garde. Ce n'est pas de la coquetterie : tant
        // que le pointeur du jeu peut disparaitre (§AQ, l'objet porte), le
        // curseur du bureau reste le seul repere, et s'en priver rendrait la
        // partie injouable au lieu de simplement laide.
        // Le curseur de l'hote s'efface : soit le materiel prend sa forme
        // (ci-dessous), soit c'est le curseur peint qui s'affiche.
        if (Environment.GetEnvironmentVariable("ISHAR_CURSEUR_HOTE") != "1")
            SDL.HideCursor();

        _texture = SDL.CreateTexture(_renderer, SDL.PixelFormat.ABGR8888,
            SDL.TextureAccess.Streaming, GameW, GameH);
        if (_texture == IntPtr.Zero)
            return Fail("SDL.CreateTexture");

        // La carte son : son absence n'empêche pas de jouer.
        _audio = new SortieAudio(_machine.Son);
        _audio.Ouvrir();

        _running = true;
        return true;
    }

    /// <summary>
    /// Boucle : les tics de VM à la cadence que le jeu se donne, les événements
    /// clavier et souris vers la VM, une image par passage.
    /// </summary>
    /// <remarks>
    /// La barrière de fin de tic d'origine (<c>IMG:3D64</c>) attend que le
    /// compteur d'interruptions atteigne <c>ss:[0C99]</c>. Ici le temps réel
    /// tient lieu de compteur : on cumule les tops d'horloge écoulés — à
    /// <see cref="Machine.TimerHz"/> — et on consomme un tic chaque fois qu'il
    /// y en a <c>TickDivider</c>. Un diviseur nul veut dire « ne pas attendre » :
    /// la barrière passait alors sans boucler, on donne un tic par image.
    /// </remarks>
    public int Run(int maxFrames)
    {
        // Le chien de garde : si l'etape ne change pas pendant dix secondes,
        // il le dit. Sans cela un gel ne se distingue pas d'une lenteur.
        var garde = new Thread(() =>
        {
            var vu = "";
            var depuis = 0;
            while (_running)
            {
                Thread.Sleep(2000);
                if (_etape == vu && ++depuis >= 5)
                {
                    var m = $"GEL : bloque a l'etape « {_etape} » "
                            + $"depuis {depuis * 2} s, tic {_ticks}"
                            + $" — machine : « {_machine.Etape} »,"
                            + $" dernier opcode {_machine.DernierOp:X2} "
                            + $"({OpcodeTable.Name((byte)_machine.DernierOp)})"
                            + $" en {_machine.DernierPc:X5}";
                    Console.Error.WriteLine(m);

                    // Et sur le DISQUE. La console d'un environnement de
                    // developpement se perd ; un gel qui ne laisse rien
                    // derriere lui oblige a redemander a celui qui jouait.
                    // Le rapport est ecrit UNE fois, au premier gel.
                    if (!_gelEcrit)
                    {
                        _gelEcrit = true;
                        _machine.EcrireRapport(new TimeoutException(m), _ticks, "gel.txt");
                    }

                    depuis = 0;
                }
                else if (_etape != vu)
                {
                    vu = _etape;
                    depuis = 0;
                }
            }
        }) { IsBackground = true, Name = "garde" };
        garde.Start();

        if (_piloteDir is not null)
            new Thread(() =>
            {
                using var ordres = new StreamReader(Path.Combine(_piloteDir, "ordres"));
                _piloteEtat = new StreamWriter(Path.Combine(_piloteDir, "etat")) { AutoFlush = true };
                while (ordres.ReadLine() is { } ligne)
                    _piloteOrdres.Enqueue(ligne);
            }) { IsBackground = true, Name = "pilote" }.Start();

        var frames = 0;
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        var precedent = 0.0;
        var tops = 0.0;

        while (_running)
        {
            while (SDL.PollEvent(out var e))
            {
                // La fenêtre fait quatre fois la taille du jeu, et le
                // letterbox ajoute des bandes : les coordonnées d'un évènement
                // de souris sont en pixels d'écran, pas dans le repère 320×200
                // que la VM attend. SDL sait faire la conversion inverse de la
                // présentation logique ; sans elle le curseur du jeu suivait la
                // souris au quart de sa course, décalé des bandes.
                SDL.ConvertEventToRenderCoordinates(_renderer, ref e);
                Handle(in e);
            }

            var maintenant = chrono.Elapsed.TotalSeconds;
            var ecoule = maintenant - precedent;
            precedent = maintenant;

            // Sans écran, la cadence n'a pas à être tenue : une seule image de
            // capture par tic, sinon l'attente rendrait les planches interminables.
            var diviseur = _machine.TickDivider;
            var dus = 1;

            // LE JEU NE VIT PAS PENDANT QUE LE PILOTE REFLECHIT.
            //
            // Sans cela, la VM tourne a pleine vitesse chaque fois que le tube
            // est vide — et quand c'est un modele qui decide, cela dure vingt
            // secondes par decision. Mesure d'une campagne pilotee de 18
            // decisions : 85 pas commandes, soit moins de dix mille tics
            // d'ordres, et 400 000 tics consommes. Deux consequences, et la
            // seconde est la grave :
            //
            //   - le budget de --frames s'epuise en pleine partie, et le jeu
            //     s'arrete sous le pilote (tube casse) ;
            //   - LE MONDE BOUGE ENTRE L'OBSERVATION ET LA DECISION. Les
            //     monstres patrouillent (DEFAUTS.md), les animations tournent :
            //     ce que le pilote a vu n'est plus ce sur quoi son ordre agit.
            //
            // On tient donc le temps du jeu immobile tant qu'aucun ordre n'est
            // en cours : file vide, aucune reponse due, aucune touche a
            // relacher. C'est ce que le canal promet — « le pilote et le jeu
            // avancent au pas, sans course ».
            var enAttente = _piloteDir is not null
                            && _piloteOrdres.IsEmpty
                            && _piloteReponse < 0 && _piloteRelache < 0;
            if (enAttente)
            {
                dus = 0;
                // L'etape doit CHANGER, sinon le chien de garde crie au gel
                // au bout de dix secondes d'attente parfaitement normale.
                _etape = $"attente d'un ordre du pilote ({++_attentes}) au tic {_ticks}";
                Thread.Sleep(1);              // ne pas brûler un cœur pour rien
            }
            else if (diviseur > 0 && !_capped)
            {
                tops += Math.Min(ecoule, 0.25) * Machine.TimerHz;   // pas de rattrapage sans fin
                dus = (int)(tops / diviseur);
                tops -= dus * (double)diviseur;
            }

            try
            {
                for (var k = 0; k < dus && _running; k++)
                {
                    _etape = $"vm tic {_ticks + 1}";
                    _machine.RunTick(50_000);
                    _ticks++;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"VM : {ex.Message}");
                _machine.EcrireRapport(ex, _ticks);
                _running = false;
            }

            // ISHAR_AUTOKEY=t1,t2,… enfonce Entree au tic demande et la relache
            // deux tics plus tard : de quoi traverser l'introduction sans écran.
            // ISHAR_SOURIS=x,y[,vx,vy] — pose la souris, et la fait dériver de
            // (vx, vy) par tic. Sans écran il n'y a personne pour la bouger, et
            // c'est la seule façon de voir si le curseur laisse une traînée :
            // un curseur qui se dessine sans se défaire ne se remarque que
            // lorsqu'il se déplace.
            if (_souris is { } dep)
            {
                // La dérive fait le tour de l'écran plutôt que de buter dessus :
                // butée, elle passerait tout l'essai coincée dans un coin, et
                // c'est justement le déplacement qu'on cherche à observer.
                static short Tourner(int v, int max) => (short)(((v % max) + max) % max);
                _machine.MouseX = Tourner(dep.X + dep.Vx * _ticks, GameW);
                _machine.MouseY = Tourner(dep.Y + dep.Vy * _ticks, GameH);
            }

            // Le scénario : la dernière entrée dont le tic est atteint.
            for (var k = _clics.Count - 1; k >= 0; k--)
                if (_ticks >= _clics[k].Tic)
                {
                    _machine.MouseX = (short)_clics[k].X;
                    _machine.MouseY = (short)_clics[k].Y;
                    _machine.MouseButtons = (short)_clics[k].Bouton;
                    break;
                }

            if (_clic is { } cq && _ticks >= cq.Debut)
            {
                _machine.MouseX = (short)cq.X;
                _machine.MouseY = (short)cq.Y;
                var phase = (_ticks - cq.Debut) % cq.Pas;
                _machine.MouseButtons = (short)(phase < 2 ? cq.Bouton : 0);
            }

            if (_autoKeys.TryGetValue(_ticks, out var touche))
            {
                _machine.Clavier.Modificateurs = touche.Mod;
                _machine.Clavier.Enfoncer(_machine.Clavier.CodeAnalysePour(touche.Code));
            }
            else if (_autoKeys.TryGetValue(_ticks - 2, out var relachee))
            {
                _machine.Clavier.Relacher(_machine.Clavier.CodeAnalysePour(relachee.Code));
                _machine.Clavier.Modificateurs = 0;
            }

            if (_piloteDir is not null)
                Piloter();

            // ISHAR_POSITION=N — les seize mots du bloc que la sauvegarde écrit
            // en premier (`op_78` copie 128 octets depuis 0x1622). C'est là que
            // vit la position du groupe : deux sauvegardes prises à deux
            // endroits ne diffèrent que par l'octet 4 de ce bloc. Sans ce
            // relevé on explore à l'aveugle, et on tourne en rond.
            if (_position > 0 && _ticks % _position == 0)
            {
                var mots = string.Join(" ", Enumerable.Range(0, 16)
                    .Select(k => $"{_machine.Memory.ReadWord(0x1622 + 2 * k):X4}"));
                Console.Error.WriteLine($"POS tic {_ticks} : {mots}");
            }

            _etape = $"rendu tic {_ticks}";
            Render();
            if (_piloteCapture is { } demandee)
            {
                WritePpm(demandee);
                _piloteCapture = null;
            }
            _etape = $"audio tic {_ticks}";
            _audio?.Alimenter();
            _etape = $"evenements tic {_ticks}";
            frames++;

            if (maxFrames > 0 && _ticks >= maxFrames)
                _running = false;
        }

        // Capture de la derniere image pour les verifications sans ecran.
        if (Environment.GetEnvironmentVariable("ISHAR_SHOT") is { Length: > 0 } shot)
            WritePpm(shot);

        return 0;
    }

    /// <summary>Un tour de l'automate du pilote : relâcher, répondre, puis l'ordre suivant.</summary>
    private void Piloter()
    {
        if (_piloteRelache >= 0 && _ticks >= _piloteRelache)
        {
            if (_piloteClic)
            {
                _machine.MouseButtons = 0;            // le bouton, pas la position
                _piloteClic = false;
            }
            else
            {
                _machine.Clavier.Relacher(_machine.Clavier.CodeAnalysePour(_piloteCar));
                _machine.Clavier.Modificateurs = 0;
            }

            _piloteRelache = -1;
        }

        if (_piloteReponse >= 0)
        {
            if (_ticks >= _piloteReponse && _piloteRelache < 0)
            {
                _piloteEtat?.WriteLine($"fait tic={_ticks}");
                _piloteReponse = -1;
            }

            return;                                   // un ordre à la fois
        }

        if (!_piloteOrdres.TryDequeue(out var ordre))
            return;

        static byte Octet(string v) => (byte)Convert.ToInt32(v, v.StartsWith("0x") ? 16 : 10);
        var c = ordre.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (c[0])
        {
            case "touche":
                _piloteCar = Octet(c[1]);
                _machine.Clavier.Modificateurs = c.Length > 2 ? Octet(c[2]) : (byte)0;
                _machine.Clavier.Enfoncer(_machine.Clavier.CodeAnalysePour(_piloteCar));
                _piloteRelache = _ticks + 2;
                _piloteReponse = _ticks + (c.Length > 3 ? int.Parse(c[3]) : 4);
                break;
            case "attends":
                _piloteReponse = _ticks + Math.Max(1, int.Parse(c[1]));
                break;
            // souris x y [bouton] — pose le curseur, enfonce deux tics, relâche.
            // La fiche de personnage et les menus n'ont pas d'équivalent
            // clavier complet : équiper une arme passe par ici.
            case "souris":
                _machine.MouseX = short.Parse(c[1]);
                _machine.MouseY = short.Parse(c[2]);
                var bouton = c.Length > 3 ? short.Parse(c[3]) : (short)1;
                if (bouton != 0)
                {
                    _machine.MouseButtons = bouton;
                    _piloteClic = true;
                    _piloteRelache = _ticks + 2;
                }

                _piloteReponse = _ticks + 4;
                break;
            case "capture":
                _piloteCapture = c[1];                // écrite après le rendu de CE tic
                _piloteReponse = _ticks + 1;
                break;
            // textes <chemin> — ce que le jeu a imprimé depuis le dernier appel.
            // Il ÉCRIT dans un fichier, comme « capture » : chaque ordre reçoit
            // exactement une ligne de réponse, et une liste versée dans le tube
            // romprait ce pas-à-pas. Les chaînes portent des retours chariot —
            // une par ligne, échappés, sans quoi une seule en recouvrirait dix.
            case "textes":
                var neuves = _machine.Texts.Skip(_piloteTextes)
                    .Select(t => t.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n"));
                File.WriteAllLines(c[1], neuves);
                _piloteTextes = _machine.Texts.Count;
                _piloteReponse = _ticks + 1;
                break;
            case "fin":
                _piloteEtat?.WriteLine($"fait tic={_ticks}");
                _running = false;
                break;
        }
    }

    private void WritePpm(string path)
    {
        using var f = File.Create(path);
        var header = System.Text.Encoding.ASCII.GetBytes($"P6\n{GameW} {GameH}\n255\n");
        f.Write(header);
        var colors = Colors();
        foreach (var index in _frame)
        {
            var px = colors[index];
            f.WriteByte((byte)(px & 0xFF));
            f.WriteByte((byte)((px >> 8) & 0xFF));
            f.WriteByte((byte)((px >> 16) & 0xFF));
        }
    }

    private void Handle(in SDL.Event e)
    {
        switch ((SDL.EventType)e.Type)
        {
            case SDL.EventType.Quit:
                _running = false;
                break;

            // F1 : l'etat de la machine par-dessus l'image. Masque par defaut —
            // l'ecran du jeu doit etre l'ecran du jeu. F12 quitte : Echap, lui,
            // appartient au jeu (la boucle du titre teste inkey == 0x1B).
            case SDL.EventType.KeyDown when e.Key.Scancode == SDL.Scancode.F1:
                _hud = !_hud;
                break;

            case SDL.EventType.KeyDown when e.Key.Scancode == SDL.Scancode.F12:
                _running = false;
                break;

            // L'INT 09h d'origine lit le port 0x60 : un code d'analyse du jeu 1,
            // pas un code SDL. On retraduit, et le Clavier fait le reste.
            case SDL.EventType.KeyDown:
                _machine.Clavier.Modificateurs = Modificateurs(e.Key.Mod);
                if (VersCodeAnalyse(e.Key.Scancode) is { } enfoncee)
                {
                    _machine.Clavier.Enfoncer(enfoncee);
                    Journaliser(e.Key.Scancode, enfoncee);
                }
                else
                {
                    Journaliser(e.Key.Scancode, null);
                }

                break;

            case SDL.EventType.KeyUp:
                _machine.Clavier.Modificateurs = Modificateurs(e.Key.Mod);
                if (VersCodeAnalyse(e.Key.Scancode) is { } relachee)
                    _machine.Clavier.Relacher(relachee);
                break;

            // cs:[11BD/11BF/11C1] : la position et les boutons, tels que le
            // rappel INT 33h du pilote les dépose (IMG:1249), et que IMG:1259
            // rend à op_86. En mode VGA — ss:[2896] = 1, ce que IMG:15715
            // établit pour tout mode au delà de 3 — la lecture ne divise ni
            // ne décale : les coordonnées du pilote SONT celles du jeu.
            case SDL.EventType.MouseMotion:
                _machine.MouseX = Borner(e.Motion.X, GameW);
                _machine.MouseY = Borner(e.Motion.Y, GameH);
                break;

            // INT 33h rend l'état des boutons en MASQUE : bit 0 le gauche,
            // bit 1 le droit, bit 2 le milieu. Un seul bouton à la fois — ce
            // que faisait le code d'avant — perdait le clic droit dès que le
            // gauche était tenu, ce dont Ishar se sert pour prendre un objet.
            case SDL.EventType.MouseButtonDown:
            case SDL.EventType.MouseButtonUp:
            {
                var bit = e.Button.Button switch
                {
                    (byte)SDL.ButtonLeft => 1,
                    (byte)SDL.ButtonRight => 2,
                    (byte)SDL.ButtonMiddle => 4,
                    _ => 0,
                };

                int masque = (ushort)_machine.MouseButtons;
                _machine.MouseButtons = (short)((SDL.EventType)e.Type == SDL.EventType.MouseButtonDown
                    ? masque | bit
                    : masque & ~bit);
                break;
            }
        }
    }

    /// <summary>
    /// Ramène une coordonnée convertie dans les bornes de l'écran du jeu.
    /// </summary>
    /// <remarks>
    /// Le letterbox laisse la souris sortir de l'image par les bandes, et la
    /// conversion rend alors des valeurs négatives ou au delà. Le pilote INT
    /// 33h, lui, bornait à la fenêtre qu'on lui avait déclarée (AX=7 / AX=8).
    /// </remarks>
    private static short Borner(float v, int max) =>
        (short)Math.Clamp((int)v, 0, max - 1);

    /// <summary>
    /// <c>ISHAR_CLAVIER=1</c> — montre ce que chaque touche devient en chemin.
    /// </summary>
    /// <remarks>
    /// Trois valeurs comptent, et une seule est visible à l'écran : la touche
    /// physique, le code d'analyse que le port <c>0x60</c> aurait donné, et le
    /// caractère que la table de <c>START.STP</c> en tire. C'est ce dernier que
    /// le jeu compare — et sur la rangée des chiffres d'un AZERTY, ce n'est pas
    /// un chiffre.
    /// </remarks>
    private void Journaliser(SDL.Scancode physique, byte? analyse)
    {
        if (Environment.GetEnvironmentVariable("ISHAR_CLAVIER") is not { Length: > 0 })
            return;

        if (analyse is not { } code)
        {
            Console.Error.WriteLine($"clavier : {physique} — sans code d'analyse (touche absente en 1994)");
            return;
        }

        var c = _machine.Clavier.Caractere(code, majuscule: false);
        var lisible = c is >= 0x20 and < 0x7F ? $" « {(char)c} »" : "";
        Console.Error.WriteLine($"clavier : {physique} -> analyse {code:X2} -> {c:X2}{lisible}");
    }

    /// <summary>
    /// Les drapeaux de modification, au format que rend <c>INT 16h AH=02h</c> —
    /// c'est ce que <c>IMG:01431</c> masque par <c>0x1F</c> pour le mode
    /// <c>oshiftkey</c>.
    /// </summary>
    private static byte Modificateurs(SDL.Keymod mod)
    {
        byte f = 0;
        if ((mod & SDL.Keymod.RShift) != 0) f |= 0x01;
        if ((mod & SDL.Keymod.LShift) != 0) f |= 0x02;
        if ((mod & SDL.Keymod.Ctrl) != 0) f |= 0x04;
        if ((mod & SDL.Keymod.Alt) != 0) f |= 0x08;
        if ((mod & SDL.Keymod.Num) != 0) f |= 0x20;
        if ((mod & SDL.Keymod.Caps) != 0) f |= 0x40;
        return (byte)(f & 0x1F);                          // IMG:01437
    }

    /// <summary>
    /// Le code d'analyse du jeu 1 que le port <c>0x60</c> aurait donné, ou
    /// <c>null</c> pour une touche que ce clavier-là n'avait pas.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La position physique compte, pas le caractère : c'est la table de
    /// <see cref="Machine"/> qui traduit ensuite, selon la disposition choisie
    /// dans <c>START.STP</c>. Un clavier AZERTY sous SDL rapporte <c>Q</c> pour
    /// la touche en haut à gauche des lettres — code d'analyse <c>0x10</c> —
    /// et la table AZERTY en fait un « a ». C'est exactement le chemin
    /// d'origine.
    /// </para>
    /// <para>
    /// Les flèches n'ont pas de code d'analyse simple : le clavier étendu les
    /// annonce par <c>E0</c> puis le code du pavé numérique. L'ISR ignore
    /// <c>E0</c> (index au delà de <c>0x70</c>) et ne retient que le second —
    /// une flèche vaut donc son chiffre du pavé, ce que l'on reproduit.
    /// </para>
    /// </remarks>
    private static byte? VersCodeAnalyse(SDL.Scancode code) => code switch
    {
        SDL.Scancode.Escape => 0x01,
        SDL.Scancode.Alpha1 => 0x02, SDL.Scancode.Alpha2 => 0x03,
        SDL.Scancode.Alpha3 => 0x04, SDL.Scancode.Alpha4 => 0x05,
        SDL.Scancode.Alpha5 => 0x06, SDL.Scancode.Alpha6 => 0x07,
        SDL.Scancode.Alpha7 => 0x08, SDL.Scancode.Alpha8 => 0x09,
        SDL.Scancode.Alpha9 => 0x0A, SDL.Scancode.Alpha0 => 0x0B,
        SDL.Scancode.Minus => 0x0C, SDL.Scancode.Equals => 0x0D,
        SDL.Scancode.Backspace => 0x0E, SDL.Scancode.Tab => 0x0F,

        SDL.Scancode.Q => 0x10, SDL.Scancode.W => 0x11, SDL.Scancode.E => 0x12,
        SDL.Scancode.R => 0x13, SDL.Scancode.T => 0x14, SDL.Scancode.Y => 0x15,
        SDL.Scancode.U => 0x16, SDL.Scancode.I => 0x17, SDL.Scancode.O => 0x18,
        SDL.Scancode.P => 0x19,
        SDL.Scancode.Leftbracket => 0x1A, SDL.Scancode.Rightbracket => 0x1B,
        SDL.Scancode.Return => 0x1C, SDL.Scancode.LCtrl => 0x1D,

        SDL.Scancode.A => 0x1E, SDL.Scancode.S => 0x1F, SDL.Scancode.D => 0x20,
        SDL.Scancode.F => 0x21, SDL.Scancode.G => 0x22, SDL.Scancode.H => 0x23,
        SDL.Scancode.J => 0x24, SDL.Scancode.K => 0x25, SDL.Scancode.L => 0x26,
        SDL.Scancode.Semicolon => 0x27, SDL.Scancode.Apostrophe => 0x28,
        SDL.Scancode.Grave => 0x29, SDL.Scancode.LShift => 0x2A,
        SDL.Scancode.Backslash => 0x2B,

        SDL.Scancode.Z => 0x2C, SDL.Scancode.X => 0x2D, SDL.Scancode.C => 0x2E,
        SDL.Scancode.V => 0x2F, SDL.Scancode.B => 0x30, SDL.Scancode.N => 0x31,
        SDL.Scancode.M => 0x32, SDL.Scancode.Comma => 0x33, SDL.Scancode.Period => 0x34,
        SDL.Scancode.Slash => 0x35, SDL.Scancode.RShift => 0x36,
        SDL.Scancode.KpMultiply => 0x37, SDL.Scancode.LAlt => 0x38,
        SDL.Scancode.Space => 0x39, SDL.Scancode.Capslock => 0x3A,

        SDL.Scancode.F1 => 0x3B, SDL.Scancode.F2 => 0x3C, SDL.Scancode.F3 => 0x3D,
        SDL.Scancode.F4 => 0x3E, SDL.Scancode.F5 => 0x3F, SDL.Scancode.F6 => 0x40,
        SDL.Scancode.F7 => 0x41, SDL.Scancode.F8 => 0x42, SDL.Scancode.F9 => 0x43,
        SDL.Scancode.F10 => 0x44,
        SDL.Scancode.NumLockClear => 0x45, SDL.Scancode.Scrolllock => 0x46,

        SDL.Scancode.Kp7 or SDL.Scancode.Home => 0x47,
        SDL.Scancode.Kp8 or SDL.Scancode.Up => 0x48,
        SDL.Scancode.Kp9 or SDL.Scancode.Pageup => 0x49,
        SDL.Scancode.KpMinus => 0x4A,
        SDL.Scancode.Kp4 or SDL.Scancode.Left => 0x4B,
        SDL.Scancode.Kp5 => 0x4C,
        SDL.Scancode.Kp6 or SDL.Scancode.Right => 0x4D,
        SDL.Scancode.KpPlus => 0x4E,
        SDL.Scancode.Kp1 or SDL.Scancode.End => 0x4F,
        SDL.Scancode.Kp2 or SDL.Scancode.Down => 0x50,
        SDL.Scancode.Kp3 or SDL.Scancode.Pagedown => 0x51,
        SDL.Scancode.Kp0 or SDL.Scancode.Insert => 0x52,
        SDL.Scancode.KpPeriod or SDL.Scancode.Delete => 0x53,

        // Le clavier de 1994 s'arrêtait là : au delà de 0x70 l'ISR ne retient
        // rien (IMG:01088), et la table ne porte que des 0xFF.
        _ => null,
    };

    /// <summary>Convertit la palette de la VM en couleurs ABGR.</summary>
    private uint[] Colors()
    {
        var colors = new uint[256];
        if (_machine.PaletteVga is { } vga)
        {
            // La machine range la palette telle que le DAC la recoit : six bits
            // par composante (ss:[0E43], IMG:5AC9). On la ramene a huit.
            for (var i = 0; i < 256; i++)
            {
                uint r = vga[i * 3] * 255u / 63, g = vga[i * 3 + 1] * 255u / 63,
                     b = vga[i * 3 + 2] * 255u / 63;
                colors[i] = 0xFF000000u | (b << 16) | (g << 8) | r;
            }
        }
        else
        {
            // Rampe métallique dorée pour les indices sans palette établie —
            // les sprites du logo emploient des valeurs < 64. Elle sera
            // remplacée par la palette que le script charge.
            for (var i = 1; i < 256; i++)
            {
                var t = Math.Min(63, i) / 63.0;
                var r = (uint)(40 + 215 * t);
                var g = (uint)(28 + 190 * t);
                var b = (uint)(8 + 120 * t);
                colors[i] = 0xFF000000u | (b << 16) | (g << 8) | r;
            }

            colors[0] = 0xFF100C08u;

            if (_machine.PaletteSt is { } st)
            {
                for (var i = 0; i < 16; i++)
                {
                    // Format ST (§15) : octet0 bits 2-0 = rouge, octet1 bits 6-4 =
                    // vert, bits 2-0 = bleu ; échelle 3 bits -> 8 bits.
                    uint r = (uint)(st[i * 2] & 7), g = (uint)((st[i * 2 + 1] >> 4) & 7), b = (uint)(st[i * 2 + 1] & 7);
                    colors[i] = 0xFF000000u | (Scale3(b) << 16) | (Scale3(g) << 8) | Scale3(r);
                }
            }
        }

        return colors;

        static uint Scale3(uint v) => v == 0 ? 0u : (uint)((v << 5) | 0x1F);
    }

    private void Render()
    {
        var colors = Colors();

        // L'écran n'est PAS effacé entre deux images. L'original travaille en
        // double tampon persistant : `draw` (IMG:3D3C) parcourt les scènes et
        // ne repeint que ce qui a bougé, via une table de fenêtres sales. Rien
        // ne remet le fond à zéro.
        //
        // C'est ce qui fait tenir l'écran-titre : à la fin de l'introduction
        // `presen` et `presti` meurent, leurs sprites disparaissent de la
        // liste, et l'image reste — le témoin ALIS montre exactement le même
        // « ISHAR — LEGEND OF THE FORTRESS » figé, avec les deux mêmes seules
        // tâches vivantes (MAIN et la musique). Effacer à chaque image rendait
        // l'écran noir dès que la présentation se terminait.
        //
        // Ce qui manque encore : l'effacement SÉLECTIF d'une entité qui meurt.
        // `killent` ne repeint le fond sous ses sprites que si le drapeau
        // `ferase` est mis — c'est pour cela que le logo s'efface franchement
        // alors que le titre reste. Faute de le modéliser, les pixels du logo
        // survivent une trentaine de tics avant que le tableau suivant les
        // recouvre.

        // Le curseur d'abord DÉFAIT : l'original le cache (IMG:F9CD) avant de
        // repeindre, et le remontre après (IMG:F89A). Sans cela il laisserait
        // une traînée partout où aucun sprite ne repasse — l'écran n'étant
        // jamais effacé.
        if (!_curseurMateriel)
            RestaurerCurseur();

        // ISHAR_EFFACE=1 : repeindre le fond avant chaque image.
        //
        // Ce N'EST PAS ce que fait l'original — il ne remet jamais le fond à
        // zéro, il restaure des FENÊTRES SALES depuis un second tampon
        // (`memfen`/`oldfen`/`trsfen` chez le second interprète, qui tient
        // `physic` et `logic` et les échange à chaque image). Faute de ce
        // mécanisme, une entité qui bouge laisse sa trace : en combat, chaque
        // position occupée garde son monstre, le portrait finit recouvert, et
        // tout se superpose.
        //
        // Effacer est le contraire du défaut : l'écran-titre s'éteint dès que
        // la présentation se termine, puisque plus personne ne le repeint. Les
        // deux comportements sont faux ; ils le sont dans des sens opposés, et
        // les comparer dit lequel des deux gêne où.
        if (_efface)
            Array.Clear(_frame);

        // La liste d'affichage de la VM : deja projetee et triee (IMG:36E1,
        // IMG:4278). Il ne reste qu'a poser les pixels.
        var blits = _machine.DisplayList();

        // ISHAR_DUMP_TIC=N — la liste d'affichage de ce tic, entiere, avec
        // l'ADRESSE du lutin de chaque bloc. Deux entrees qui partagent la meme
        // adresse a quelques pixels d'ecart sont un DOUBLON : le meme sprite
        // pose deux fois, une fois a sa place d'avant et une fois a la nouvelle.
        if (_dumpTic > 0 && _ticks >= _dumpTic && _ticks < _dumpTic + 600)
            foreach (var b in blits.OrderBy(b => b.Sprite.Pixels)
                         .Where(b => _dumpLutin is null
                                     || b.Sprite.Pixels.ToString("X5") == _dumpLutin))
                System.Console.Error.WriteLine(
                    $"BLIT tic {_ticks} lutin {b.Sprite.Pixels:X5} {b.Sprite.Width}x{b.Sprite.Height} "
                    + $"en ({b.X},{b.Y}) prof {b.Depth} prio {b.Priority}");
        if (_sonde > 0 && _ticks % _sonde == 0)
            System.Console.Error.WriteLine(
                $"SONDE tic {_ticks} : blits {blits.Count}, libres {_machine.SondeLibres()}, "
                + $"tenus {_machine.SondeTenus}, aberrants {_machine.MaillonsAberrants}, "
                + $"ctx {_machine.Contextes.Nes} nes/{_machine.Contextes.Rendus} rendus/"
                + $"{_machine.Contextes.Reutilises} repris/"
                + $"{_machine.Contextes.Libres} trous de {_machine.Contextes.Octets} o, "
                + $"alloc {_machine.SondeAlloc:X5}"
                + $", suivies {_machine.EntitesSuivies}"
                + $", nb->txt {_machine.ConversionsNombre}"
                + $", rejets {_machine.Rejets.SansLutin} sans lutin/"
                + $"{_machine.Rejets.ElementsCaches} elem. caches/"
                + $"{_machine.Rejets.ElementInconnu} elem. INCONNU"
                + $"\n         pres de la souris : "
                + (blits.Where(b => Math.Abs(b.X + b.Sprite.Width / 2 - _machine.MouseX) < 40
                                 && Math.Abs(b.Y + b.Sprite.Height / 2 - _machine.MouseY) < 40)
                        .Select(b => $"({b.X},{b.Y}) {b.Sprite.Width}x{b.Sprite.Height} p{b.Depth}")
                        .DefaultIfEmpty("aucun blit").Aggregate((x, y) => x + " " + y))
                + $"\n         souris ({_machine.MouseX},{_machine.MouseY}) bouton "
                + $"{_machine.MouseButtons}, pointeur "
                + (_machine.PointeurVisible ? "visible" : "CACHE")
                + $", bloc {(_machine.PointeurBloc is { } pb ? pb.ToString("X5") : "aucun")}"
                + $"\n         elements : {_machine.DecrireElements()}"
                + $"\n         opcodes a effet perdu : "
                + (_machine.FallbackOpcodes.Count == 0 ? "aucun"
                   : string.Join(" ", _machine.FallbackOpcodes.OrderBy(o => o)
                       .Select(o => $"{o:X2} {Vm.OpcodeTable.Name(o)}"))));
        foreach (var b in blits)
            DrawSprite(b);

        // Les pixels que `cplot` a déposés (IMG:649A) : le seul tracé direct
        // qui survive dans le portage PC. Après la liste d'affichage, comme
        // l'original qui écrit dans la mémoire vidéo une fois la scène peinte.
        foreach (var (px, py, couleur, ouExclusif) in _machine.PixelsPoses)
        {
            if (px is < 0 or >= GameW || py is < 0 or >= GameH)
                continue;
            var k = py * GameW + px;
            _frame[k] = ouExclusif ? (byte)(_frame[k] ^ couleur) : couleur;
        }

        _machine.PixelsPoses.Clear();

        // `cboxf` (IMG:64D0) : lui aussi hors liste d'affichage, lui aussi
        // apres elle. L'original remplit l'enregistrement d'indice zero — celui
        // sur lequel la chaine se termine — et appelle le pilote sur-le-champ.
        foreach (var (rx, ry, largeur, hauteur, couleur) in _machine.RectanglesPoses)
        {
            var x0 = Math.Clamp((int)rx, 0, GameW);
            var y0 = Math.Clamp((int)ry, 0, GameH);
            var x1 = Math.Clamp(rx + largeur, 0, GameW);
            var y1 = Math.Clamp(ry + hauteur, 0, GameH);
            if (x1 <= x0 || y1 <= y0)
                continue;                             // entierement hors ecran

            for (var y = y0; y < y1; y++)
                Array.Fill(_frame, couleur, y * GameW + x0, x1 - x0);
        }

        _machine.RectanglesPoses.Clear();

        // La planche se prend ICI, avant le curseur. Le témoin fait de même —
        // `alis_dump_ppm` précède `sys_dirty_mouse` dans son `sys_render` — et
        // sans cette précaution la comparaison au pixel rapporterait deux cents
        // écarts par image, ceux du curseur, là où la souris se trouve.
        //
        // ISHAR_SHOTS=<rep>:<pas> : une image tous les <pas> tics de VM. Les
        // captures et --frames se comptent en tics, pas en images : c'est le
        // temps du jeu, et il reste comparable d'une exécution à l'autre.
        if (_shotDir is not null && _ticks / _shotStep > _dernierCliche)
        {
            _dernierCliche = _ticks / _shotStep;
            WritePpm(Path.Combine(_shotDir, $"tic{_ticks:D5}.ppm"));
        }

        if (_machine.JournalSac)
            System.Console.Error.WriteLine(_machine.ReleveSac(blits.Count));

        if (_curseurMateriel)
            MajCurseurMateriel();
        else
            DessinerCurseur();

        // La palette s'applique ICI, une fois par image et sur tout l'écran :
        // c'est le rôle du DAC. Les pixels posés sous une palette et affichés
        // sous une autre changent donc de couleur, comme sur la machine.
        for (var i = 0; i < _frame.Length; i++)
            _rgb[i] = colors[_frame[i]];

        unsafe
        {
            fixed (uint* px = _rgb)
            {
                SDL.UpdateTexture(_texture, IntPtr.Zero, (IntPtr)px, GameW * sizeof(uint));
            }
        }

        SDL.RenderClear(_renderer);
        SDL.RenderTexture(_renderer, _texture, IntPtr.Zero, IntPtr.Zero);

        // Etat de la machine, par-dessus le canevas (F1). Il n'entre pas dans
        // _frame : la capture ISHAR_SHOT montre l'image du jeu, sans surcouche.
        if (_hud)
        {
            var palette = _machine.PaletteVga is not null ? "VGA"
                : _machine.PaletteSt is not null ? "ST"
                : "aucune";
            SDL.SetRenderDrawColor(_renderer, 235, 235, 240, 255);
            SDL.RenderDebugText(_renderer, 4f, 4f,
                $"Ishar VM  tic {_ticks}  sprites {blits.Count}  palette {palette}");
            // La souris et le pointeur, sur le bandeau : c'est ce qui permet de
            // dire en un coup d'oeil si un pointeur qui « ne bouge plus » est un
            // pointeur fige (la position n'avance pas) ou un OBJET fige pris pour
            // lui (la position avance, mais le dessin reste). Les deux pannes
            // n'ont rien a voir, et rien d'autre a l'ecran ne les separe.
            SDL.RenderDebugText(_renderer, 4f, GameH - 22f,
                $"souris {_machine.MouseX},{_machine.MouseY} bouton {_machine.MouseButtons}  "
                + $"ptr {(_machine.PointeurVisible ? "vu" : "cache")} "
                + (_machine.PointeurBloc is { } pb ? pb.ToString("X5") : "-"));
            SDL.RenderDebugText(_renderer, 4f, GameH - 12f,
                _machine.Clavier.Derniere == 0
                    ? "F1: etat  F12: quitter"
                    : $"touche {_machine.Clavier.Derniere:X2}");
        }

        SDL.RenderPresent(_renderer);
    }

    /// <summary>
    /// Dessine un bloc résolu : rectangle plein, ou 4 ou 8 bits par pixel,
    /// transparent ou opaque, décalé de la base de palette du bloc. Le miroir
    /// (<c>enr.+0x23</c>) retourne la ligne horizontalement.
    /// </summary>
    private void DrawSprite(in Machine.Blit b)
    {
        var s = b.Sprite;
        var stride = s.Bits == 4 ? (s.Width + 1) / 2 : s.Width;

        for (var y = 0; y < s.Height; y++)
        for (var x = 0; x < s.Width; x++)
        {
            var px = b.X + (b.Mirror ? s.Width - 1 - x : x);
            var py = b.Y + y;
            if (px is < 0 or >= GameW || py is < 0 or >= GameH)
                continue;

            byte v;
            try
            {
                v = s.Bits switch
                {
                    0 => s.Fill,
                    4 => Quartet(s, stride, x, y),
                    _ => _machine.Memory.ReadByte(s.Pixels + y * stride + x),
                };
            }
            catch (IndexOutOfRangeException)
            {
                return;
            }

            if (v != 0 || s.Opaque)
                _frame[py * GameW + px] = v;
        }
    }

    // Le curseur de souris — ss:[0CA6/0CA8] sa position, ss:[0CAA] le tampon
    // de ce qu'il recouvre, ss:[0CB4] son dessin.
    private (int X, int Y, int Vx, int Vy)? _souris;
    private readonly byte[] _sousCurseur = new byte[16 * 16];
    private int _curseurX = -1, _curseurY = -1, _curseurL, _curseurH;

    /// <summary>
    /// <c>IMG:F9CD</c> — remet en place les pixels que le curseur recouvrait.
    /// </summary>
    /// <remarks>
    /// Le tampon porte son propre en-tête : l'endroit, la largeur et la
    /// hauteur effectivement sauvées. C'est cela qui rend la restauration juste
    /// même quand le curseur déborde d'un bord — la découpe est décidée à la
    /// sauvegarde, pas à la restitution.
    /// </remarks>
    private void RestaurerCurseur()
    {
        if (_curseurX < 0)
            return;

        for (var y = 0; y < _curseurH; y++)
        for (var x = 0; x < _curseurL; x++)
            _frame[(_curseurY + y) * GameW + _curseurX + x] = _sousCurseur[y * 16 + x];

        _curseurX = -1;
    }

    /// <summary>
    /// <c>IMG:F96A</c> puis <c>IMG:F8B8</c> — sauve le fond, puis pose le
    /// dessin du curseur par-dessus.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Le curseur fait <b>seize pixels de côté</b>, quoi que dise l'en-tête de
    /// son bloc : les largeurs et hauteurs de <c>IMG:F8CC</c> et <c>IMG:F8DE</c>
    /// sont écrites en dur, et seuls les bords de l'écran les raccourcissent —
    /// à partir de la ligne 184 et de la colonne 304.
    /// </para>
    /// <para>
    /// Le zéro y est transparent, comme partout ailleurs (<c>IMG:F910</c> :
    /// <c>test al,al / je</c>), et les trois formats de bloc que le reste du
    /// moteur connaît s'y retrouvent — 4 bits nu, 4 bits avec base, 8 bits.
    /// </para>
    /// </remarks>
    private void DessinerCurseur()
    {
        if (!_machine.PointeurVisible || _machine.PointeurBloc is not { } bloc)
            return;

        if (_machine.SpriteDuBloc(bloc) is not { } s)
            return;

        var cx = Math.Clamp((int)_machine.MouseX, 0, GameW - 1);
        var cy = Math.Clamp((int)_machine.MouseY, 0, GameH - 1);
        var l = Math.Min(16, GameW - cx);                 // IMG:F8E1
        var h = Math.Min(16, GameH - cy);                 // IMG:F8CF

        for (var y = 0; y < h; y++)
        for (var x = 0; x < l; x++)
            _sousCurseur[y * 16 + x] = _frame[(cy + y) * GameW + cx + x];

        (_curseurX, _curseurY, _curseurL, _curseurH) = (cx, cy, l, h);

        // La source fait toujours seize de large, découpe ou pas.
        var pas = s.Bits == 4 ? 8 : 16;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < l; x++)
        {
            byte v;
            try
            {
                v = s.Bits switch
                {
                    0 => s.Fill,
                    4 => QuartetCurseur(s, pas, x, y),
                    _ => _machine.Memory.ReadByte(s.Pixels + y * pas + x),
                };
            }
            catch (IndexOutOfRangeException)
            {
                return;
            }

            if (v != 0)
                _frame[(cy + y) * GameW + cx + x] = v;
        }
    }

    // -- le curseur MATERIEL -------------------------------------------------
    //
    // Le portage PC peint son curseur dans la memoire video : le pilote
    // l'efface a son ancienne place (`lcall 0E97:001C`) et le redessine a la
    // nouvelle (`0E97:0020`) des que la souris bouge (`IMG:670D`), et
    // l'enregistrement 3 (`ss:[0BE8] + ss:[0CAE]`) porte sa fenetre sale pour
    // que le reste du moteur sache repeindre dessous.
    //
    // Nous n'avons pas de fenetres sales : notre equivalent est le save-under
    // de `RestaurerCurseur`/`DessinerCurseur`. Le second interprete, lui, tient
    // le curseur du jeu pour un curseur SYSTEME — `sys_dirty_mouse` construit un
    // `SDL_Cursor` depuis `desmouse` et le pose. C'est ce que nous faisons ici.
    //
    // La deviation est assumee, et son interet est precis : un curseur materiel
    // est deplace par le serveur graphique, pas par notre boucle. Il ne PEUT
    // pas se figer, ni prendre du retard sur la souris, ni laisser de trainee.
    // `ISHAR_CURSEUR=peint` rend l'ancien comportement.

    private IntPtr _curseurSdl;
    private (int Bloc, long Palette) _curseurSignature = (-1, -1);

    private readonly bool _curseurMateriel =
        Environment.GetEnvironmentVariable("ISHAR_CURSEUR") != "peint";

    /// <summary>
    /// Accorde le curseur systeme sur ce que la VM demande : la forme posee par
    /// <c>cdefmouse</c>, et la visibilite posee par <c>cmouson</c>/<c>cmousoff</c>.
    /// </summary>
    private void MajCurseurMateriel()
    {
        if (!_machine.PointeurVisible || _machine.PointeurBloc is not { } bloc
            || _machine.SpriteDuBloc(bloc) is not { } s)
        {
            SDL.HideCursor();
            return;
        }

        // La palette entre dans la signature : le meme bloc sous une autre
        // palette n'est pas le meme dessin, et le DAC change en cours de jeu.
        long somme = 0;
        if (_machine.PaletteVga is { } pal)
            for (var k = 0; k < pal.Length; k++)
                somme = somme * 31 + pal[k];

        if (_curseurSignature != (bloc, somme))
        {
            _curseurSignature = (bloc, somme);
            ConstruireCurseur(s);
        }

        SDL.ShowCursor();
    }

    /// <summary>
    /// Bâtit le curseur systeme depuis le lutin : seize sur seize, l'indice
    /// zero transparent — les memes regles que <c>IMG:F8B8</c>.
    /// </summary>
    private void ConstruireCurseur(in Machine.Sprite s)
    {
        var couleurs = Colors();
        var px = new uint[16 * 16];
        var pas = s.Bits == 4 ? 8 : 16;

        for (var y = 0; y < 16; y++)
        for (var x = 0; x < 16; x++)
        {
            byte v;
            try
            {
                v = s.Bits switch
                {
                    0 => s.Fill,
                    4 => QuartetCurseur(s, pas, x, y),
                    _ => _machine.Memory.ReadByte(s.Pixels + y * pas + x),
                };
            }
            catch (IndexOutOfRangeException)
            {
                v = 0;                                    // hors image : transparent
            }

            px[y * 16 + x] = v == 0 ? 0u : couleurs[v];
        }

        IntPtr surface;
        unsafe
        {
            fixed (uint* p = px)
            {
                surface = SDL.CreateSurfaceFrom(16, 16, SDL.PixelFormat.ABGR8888,
                    (IntPtr)p, 16 * sizeof(uint));
            }
        }

        if (surface == IntPtr.Zero)
            return;

        // Le point chaud est le coin : le pilote d'origine pose le dessin A la
        // position rendue par INT 33h, sans decalage (IMG:F8C8).
        var neuf = SDL.CreateColorCursor(surface, 0, 0);
        SDL.DestroySurface(surface);
        if (neuf == IntPtr.Zero)
            return;

        SDL.SetCursor(neuf);
        if (_curseurSdl != IntPtr.Zero)
            SDL.DestroyCursor(_curseurSdl);
        _curseurSdl = neuf;
    }

    /// <summary>Le pixel 4 bits d'un curseur : source de seize de large.</summary>
    private byte QuartetCurseur(in Machine.Sprite s, int pas, int x, int y)
    {
        var paire = _machine.Memory.ReadByte(s.Pixels + y * pas + x / 2);
        var q = (x & 1) == 0 ? paire >> 4 : paire & 0x0F;
        return q == 0 ? (byte)0 : (byte)(q + s.Base);
    }

    /// <summary>Le pixel d'un bloc 4 bits : quartet haut d'abord, décalé de la base.</summary>
    private byte Quartet(in Machine.Sprite s, int stride, int x, int y)
    {
        var paire = _machine.Memory.ReadByte(s.Pixels + y * stride + x / 2);
        var q = (x & 1) == 0 ? paire >> 4 : paire & 0x0F;
        return q == 0 ? (byte)0 : (byte)(q + s.Base);
    }

    public void Dispose()
    {
        _audio?.Dispose();
        if (_texture != IntPtr.Zero)
            SDL.DestroyTexture(_texture);
        if (_renderer != IntPtr.Zero)
            SDL.DestroyRenderer(_renderer);
        if (_window != IntPtr.Zero)
            SDL.DestroyWindow(_window);
        SDL.Quit();
    }

    private static bool Fail(string what)
    {
        Console.Error.WriteLine($"{what} a echoue : {SDL.GetError()}");
        return false;
    }
}

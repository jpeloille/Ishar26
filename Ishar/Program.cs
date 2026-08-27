using Ishar;
using Ishar.Io;
using Ishar.Vm;

// Point d'entrée : lit les arguments, puis laisse Game gérer la fenêtre et la boucle.
var maxFrames = 0;              // 0 = tourne jusqu'à la fermeture de la fenêtre
string? verifyDir = null;       // --verify-io : contrôle du codec, sans fenêtre
string? referenceDir = null;
string? exportDir = null;       // --export-png : sortie des blocs graphiques en PNG
string? outDir = null;          // --out : destination de l'export
string? verifyPngDir = null;    // --verify-png : test d'or de l'export, sans fenêtre
string? sourceDir = null;       // --source : les .IO auxquels comparer les PNG
var facteur = 1;                // --facteur : échelle attendue des PNG contrôlés
string? paletteSource = null;   // --palette : ressource dont les palettes servent de fond
string? bootPath = null;        // --boot : démarre la VM sur MAIN.IO (trace, sans fenêtre)
string? gamePath = null;        // --game : chemin de MAIN.IO (sinon auto-détecté)
var demo = false;               // --demo : l'ancien carré bleu du template SDL
int? entry = null;              // --entry : point d'entrée imposé, pour les essais
var verbose = false;

for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];

    if (arg is "-h" or "--help")
    {
        PrintUsage();
        return 0;
    }

    if (arg == "--demo")
    {
        demo = true;
        continue;
    }

    if (arg == "--game")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--game attend le chemin de MAIN.IO.");
            return 2;
        }

        gamePath = args[++i];
        continue;
    }

    if (arg == "--boot")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--boot attend le chemin de MAIN.IO.");
            return 2;
        }

        bootPath = args[++i];
        continue;
    }

    if (arg == "--entry")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--entry attend un offset (décimal ou 0x...).");
            return 2;
        }

        var v = args[++i];
        entry = v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? Convert.ToInt32(v[2..], 16)
            : int.Parse(v);
        continue;
    }

    // --clavier : ce que chaque touche donne au jeu, dans la disposition que
    // START.STP a choisie. Le jeu ne compare jamais un code de touche : il
    // compare le CARACTERE que l'ISR d'origine (IMG:01090) tire de sa table
    // sans majuscule. Sur un AZERTY, la rangee des chiffres n'en donne pas.
    if (arg == "--clavier")
    {
        var repertoire = i + 1 < args.Length && !args[i + 1].StartsWith('-') ? args[++i] : null;
        var reglages = Reglages.Charger(repertoire);
        var clavier = new Clavier(reglages.Clavier);
        Console.WriteLine(reglages.Decrire());
        Console.WriteLine();

        void Ligne(string titre, (string Nom, byte Code)[] touches)
        {
            Console.Write($"  {titre,-22}");
            foreach (var (nom, code) in touches)
            {
                var c = clavier.Caractere(code, majuscule: false);
                var m = clavier.Caractere(code, majuscule: true);
                var lisible = c is >= 0x20 and < 0x7F ? ((char)c).ToString() : $"<{c:X2}>";
                var lisibleMaj = m is >= 0x20 and < 0x7F ? ((char)m).ToString() : $"<{m:X2}>";
                Console.Write($"{nom}={lisible}({lisibleMaj}) ");
            }

            Console.WriteLine();
        }

        Ligne("rangee des chiffres", [("1", 0x02), ("2", 0x03), ("3", 0x04), ("4", 0x05)]);
        Ligne("pave numerique", [("1", 0x4F), ("2", 0x50), ("3", 0x51), ("4", 0x4B)]);
        Ligne("lettres (haut)", [("A", 0x10), ("Z", 0x11), ("E", 0x12), ("R", 0x13)]);
        Console.WriteLine();
        Console.WriteLine("  Entre parentheses : ce que donnerait la table avec majuscule.");
        Console.WriteLine("  Elle est chargee mais JAMAIS lue : l'ISR d'origine n'indexe que");
        Console.WriteLine("  cs:[04BE], la table sans majuscule (IMG:01090 et IMG:010A6).");
        Console.WriteLine("  Un menu qui attend « 1 » veut donc le PAVE NUMERIQUE.");
        return 0;
    }

    if (arg == "--vm-info")
    {
        var (leaves, unary, binary, nulls) = OperandModes.Census();
        Console.WriteLine("Table des modes du décodeur d'opérandes (IMG:0x01F2),");
        Console.WriteLine($"modes 0x00 à 0x{OperandModes.MaxMode:X2} SEULEMENT :");
        Console.WriteLine($"  feuilles           : {leaves}   (§12 : 28)");
        Console.WriteLine($"  opérateurs unaires : {unary}   (§12 : 13, +1 : le mode 68 est un `not` unaire)");
        Console.WriteLine($"  opérateurs binaires: {binary}   (§12 : 16, -1 : idem)");
        Console.WriteLine($"  entrées nulles     : {nulls}    (§12 : 2 — modes 3C et 3E)");
        Console.WriteLine($"  total              : {leaves + unary + binary + nulls}   (§12 : 59)");

        var conforme = (leaves, unary, binary, nulls) == (28, 14, 15, 2);
        Console.WriteLine(conforme ? "\nconforme au dossier." : "\nECART avec le dossier.");

        // Ce releve ne couvre PAS toute la table. `IMG:69AE` indexe par l'octet
        // de mode NON DOUBLE, et la table va de 0x00 a 0xA8 — 85 entrees — puis
        // s'arrete : `cs:[0x1F2 + 0xAA]` est `cs:[0x29C]`, la table des
        // destinations. Le releve complet demande l'image depaquetee, que ce
        // programme n'a pas : il est dans `re/modes.py`.
        Console.WriteLine("\nLa vraie table va de 0x00 à 0xA8 — 85 entrées — "
                          + "l'octet de mode n'étant pas doublé.");
        Console.WriteLine("Elle s'arrête là parce que cs:[0x1F2+0xAA] = cs:[0x29C] "
                          + "est la table des destinations :");
        Console.WriteLine("  0x024 opcodes 231 | 0x1F2 modes 85 | "
                          + "0x29C destinations 30 | 0x2D8 les mêmes en « += »");
        Console.WriteLine("Ce relevé n'en couvre que le début ; le compte complet "
                          + "est `python3 re/modes.py`.");
        return conforme ? 0 : 1;
    }

    if (arg == "--verify-io")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--verify-io attend un répertoire.");
            return 2;
        }

        verifyDir = args[++i];
        continue;
    }

    if (arg == "--reference")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--reference attend un répertoire.");
            return 2;
        }

        referenceDir = args[++i];
        continue;
    }

    if (arg == "--export-png")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--export-png attend un répertoire de .IO.");
            return 2;
        }

        exportDir = args[++i];
        continue;
    }

    if (arg == "--out")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--out attend un répertoire de destination.");
            return 2;
        }

        outDir = args[++i];
        continue;
    }

    if (arg == "--verify-png")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--verify-png attend un répertoire de PNG.");
            return 2;
        }

        verifyPngDir = args[++i];
        continue;
    }

    if (arg == "--source")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--source attend un répertoire de .IO.");
            return 2;
        }

        sourceDir = args[++i];
        continue;
    }

    if (arg == "--facteur")
    {
        if (i + 1 >= args.Length || !int.TryParse(args[++i], out facteur) || facteur < 1)
        {
            Console.Error.WriteLine("--facteur attend un entier d'au moins 1.");
            return 2;
        }

        continue;
    }

    if (arg == "--palette")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("--palette attend un fichier .IO.");
            return 2;
        }

        paletteSource = args[++i];
        continue;
    }

    if (arg is "-v" or "--verbose")
    {
        verbose = true;
        continue;
    }

    if (arg == "--frames")
    {
        if (i + 1 >= args.Length || !int.TryParse(args[++i], out maxFrames) || maxFrames < 0)
        {
            Console.Error.WriteLine("--frames attend un entier positif.");
            return 2;
        }

        continue;
    }

    Console.Error.WriteLine($"Argument inconnu : {arg}");
    PrintUsage();
    return 2;
}

// Contrôle du codec : pas de fenêtre, code de retour exploitable en CI.
if (verifyDir is not null)
    return IoGoldenCheck.Run(verifyDir, referenceDir, verbose);

// Export des assets : décompression, table de blocs, PNG indexés.
if (exportDir is not null)
    return ExportPng.Run(exportDir, outDir ?? "png", paletteSource, verbose);

// Test d'or de l'export : chaque PNG doit rendre l'octet exact de son bloc.
if (verifyPngDir is not null)
{
    if (sourceDir is null)
    {
        Console.Error.WriteLine("--verify-png attend aussi --source <répertoire des .IO>.");
        return 2;
    }

    return VerifierPng.Run(verifyPngDir, sourceDir, facteur, verbose);
}

if (bootPath is not null)
{
    var trace = new Trace
    {
        // Meme regle que la vue : la trace entiere n'est retenue que si on la
        // demande. Le recensement par opcode, lui, reste exact quoi qu'il
        // arrive — il est tenu a part.
        Limite = Environment.GetEnvironmentVariable("ISHAR_TRACE") is { Length: > 0 } ? 0 : 4096,
    };
    var machine = Machine.Boot(File.ReadAllBytes(bootPath), trace);

    machine.GameDirectory = Path.GetDirectoryName(Path.GetFullPath(bootPath));
    Console.WriteLine(machine.Layout.Describe());
    Console.WriteLine();

    if (entry is not null)
    {
        machine.SetPc(entry.Value);
        Console.WriteLine($"point d'entree impose : {entry.Value:X5}\n");
    }
    else if (machine.Schedule(0))
    {
        Console.WriteLine($"contexte de l'objet 0 : {machine.Context:X5}");
        machine.EnterMain();
    }

    // Tous les tics passent par l'ordonnanceur, le premier compris : c'est lui
    // qui range le point d'arret du fil principal (IMG:26B2). Executer le tic 1
    // en dehors laissait bp-8 sur le point d'entree, et MAIN repartait de son
    // debut au tic 2. --entry reste un raccourci d'essai, hors ordonnanceur.
    // --frames N fixe le nombre de tics (12 par defaut).
    var ticks = maxFrames > 0 ? maxFrames : 12;
    // ISHAR_AUTOKEY=tic[:code],… — le code est celui que le jeu RECOIT (de
    // l'ASCII : 0x0D Entree, 0x1B Echap, 0x78 « x »), pas un code d'analyse.
    // C'est le meme espace que celui du second interprete, donc les deux
    // executions restent comparables touche par touche. Sans code : Entree.
    var autoKeys = new Dictionary<int, byte>();
    if (Environment.GetEnvironmentVariable("ISHAR_AUTOKEY") is { Length: > 0 } touches)
        foreach (var t in touches.Split(','))
        {
            var champs = t.Split(':');
            if (!int.TryParse(champs[0], out var tic))
                continue;
            byte code = 0x0D;
            if (champs.Length > 1)
                code = (byte)Convert.ToInt32(champs[1], champs[1].StartsWith("0x") ? 16 : 10);
            autoKeys[tic] = code;
        }

    // ISHAR_WAV=<fichier> : grave ce que la partie sonore produit. Sans écran
    // il n'y a pas d'horloge : chaque tic dure `TickDivider / TimerHz` seconde,
    // ce qui donne exactement le nombre d'échantillons à rendre. C'est la même
    // mesure que le temps de jeu affiché dans la trace, donc comparable.
    var gravure = Environment.GetEnvironmentVariable("ISHAR_WAV");
    var pcm = gravure is null ? null : new List<short>();

    void Graver()
    {
        if (pcm is null)
            return;

        var duree = Math.Max((byte)1, machine.TickDivider) / Machine.TimerHz;
        var n = (int)(Son.FrequenceSortie * duree);
        var tranche = new short[n];
        machine.Son.Restituer(tranche);
        pcm.AddRange(tranche);
    }

    var steps = entry is not null ? machine.Run(50_000) : machine.RunTick(50_000).Steps;
    Graver();
    var total = steps;
    var reached = 1;
    for (var tick = 2; tick <= ticks && steps > 0; tick++)
    {
        reached = tick;

        // ISHAR_AUTOKEY=t1,t2,… enfonce Entree aux tics demandes et la relache
        // deux tics plus tard. Rien par defaut : une touche injectee fait sortir
        // aussitot toute boucle « tant que touche == 0 », et la trace ne montre
        // plus la sequence telle qu'elle se deroule d'elle-meme.
        if (autoKeys.TryGetValue(tick, out var code))
        {
            machine.Clavier.Enfoncer(machine.Clavier.CodeAnalysePour(code));
            Console.WriteLine($"tic {tick} : touche {code:X2} enfoncee");
        }
        else if (autoKeys.TryGetValue(tick - 2, out var relachee))
        {
            machine.Clavier.Relacher(machine.Clavier.CodeAnalysePour(relachee));
        }

        (steps, var again) = machine.RunTick(50_000);
        Graver();
        total += steps;
        if (ticks <= 24)
            Console.WriteLine($"tic {tick} : {steps} instruction(s){(again ? ", tic cede" : "")}");
        if (!again)
            break;
    }

    Console.WriteLine($"\n{reached} tic(s) execute(s) sur {ticks} demande(s)");

    if (pcm is not null && gravure is not null)
    {
        EcrireWav(gravure, pcm, Son.FrequenceSortie);
        Console.WriteLine($"son grave : {pcm.Count} echantillon(s), "
                          + $"{pcm.Count / (double)Son.FrequenceSortie:F1} s -> {gravure}");
    }

    var liste = machine.DisplayList();
    Console.WriteLine($"liste d'affichage : {liste.Count} bloc(s), palette "
                      + (machine.PaletteVga is null ? "aucune" : "VGA")
                      + (machine.PaletteSale ? ", fondu en cours" : ""));
    var vivantes = 0;
    foreach (var (e, ctx, awake, pc, nrec, taille) in machine.Tasks())
    {
        vivantes += taille;
        Console.WriteLine($"    tache {e,2} : contexte {ctx:X5}, {(awake ? "eveillee" : "endormie")}, "
                          + $"PC {pc:X5}, {nrec} enregistrement(s), bloc de {taille} o");
    }

    Console.WriteLine($"    blocs vivants : {vivantes} o");
    foreach (var (id, flags, node, chaine, tracables) in machine.ElementsState())
        Console.WriteLine($"    element {id:X} : drapeaux {flags:X2}, noeud {node:X5}, "
                          + $"{chaine} enregistrement(s), {tracables} tracable(s)");
    if (machine.Texts.Count > 0)
    {
        // Les chaines du jeu portent des retours chariot : sans les neutraliser
        // le terminal recouvre sa propre ligne, et le releve parait tronque.
        var propres = machine.Texts.Select(t => t.Replace("\r", "\\r").Replace("\n", "\\n"));
        Console.WriteLine($"    textes imprimes : {string.Join(" | ", propres)}");
    }
    // ISHAR_DUMP=<adresse>[:<longueur>] — un coup d'oeil dans l'image, en
    // hexadecimal. Les adresses des diagnostics ci-dessous sont absolues ;
    // sans ce releve il n'y a aucun moyen de voir ce qu'elles designent.
    if (Environment.GetEnvironmentVariable("ISHAR_DUMP") is { Length: > 0 } zone)
        foreach (var d in zone.Split(','))
        {
            var ch = d.Split(':');
            var a = Convert.ToInt32(ch[0], 16);
            var l = ch.Length > 1 ? Convert.ToInt32(ch[1], 16) : 0x40;
            Console.WriteLine($"    memoire {a:X5}..{a + l - 1:X5} :");
            for (var o = 0; o < l; o += 16)
            {
                var octets = string.Join(' ', Enumerable.Range(0, Math.Min(16, l - o))
                    .Select(k => machine.Memory.ReadByte(a + o + k).ToString("X2")));
                Console.WriteLine($"      {a + o:X5}  {octets}");
            }
        }

    foreach (var (el, rec, entree, bloc, type) in machine.RecordsMuets().Take(12))
        Console.WriteLine($"    MUET element {el:X} : enr {rec:X5}, entree {entree:X5}, "
                          + $"bloc {bloc:X5}, type {(type < 0 ? "hors image" : type.ToString("X2"))}");
    foreach (var b in liste.Take(verbose ? 400 : 12))
        Console.WriteLine($"    {b.Sprite.Width}x{b.Sprite.Height} {b.Sprite.Bits} bits"
                          + $" en ({b.X},{b.Y}) prof {b.Depth} ordre {b.Ordre} prio {b.Priority}");
    // Recensement des opcodes franchis : la colonne « porte » dit si Advance a
    // un cas explicite, le nom vient de la table ALIS (cf. FINDINGS-SUITE §W).
    // ISHAR_TRACE=<fichier> : la trace au format « decalage-dans-le-script,
    // opcode », le seul comparable avec un autre interprete — les adresses
    // absolues, elles, dependent de la disposition memoire de chacun.
    EcrireTrace(trace, machine.Layout.ScriptOffset);

    // ISHAR_MODES=<fichier> : « octet de mode, nombre de franchissements ».
    // `re/modes.py <fichier>` s'en sert pour distinguer un mode LU d'un mode
    // VERIFIE PAR EXECUTION — la meme distinction que pour les opcodes.
    if (Environment.GetEnvironmentVariable("ISHAR_MODES") is { Length: > 0 } sortieModes)
    {
        using var wm = new StreamWriter(sortieModes);
        for (var mo = 0; mo < 256; mo++)
            if (machine.ModesVus[mo] > 0)
                wm.WriteLine($"{mo:x2} {machine.ModesVus[mo]}");
    }

    Console.WriteLine($"tri d'affichage : {machine.ExAequoTri:N0} ex aequo, {machine.DesordreTri:N0} en desordre,"
                      + $" {machine.ChainesCassees:N0} chaine(s) bouclee(s)");
    Console.WriteLine($"budgets de pas epuises : {machine.BudgetsEpuises:N0}");
    var modesFranchis = machine.ModesVus.Count(n => n > 0);
    Console.WriteLine($"modes d'operande franchis : {modesFranchis} distinct(s), "
                      + $"{machine.ModesVus.Sum():N0} evaluation(s)");

    Console.WriteLine($"sauvegardes : {machine.RepertoireSauvegardes ?? "(aucune)"}");
    // Le trace direct — `cplot` (79) et `cboxf` (7C) — n'a de preneur que dans
    // la fenetre ; sous --boot il s'accumule. Le compte le dit, plutot que de
    // laisser une liste grossir sans que personne ne le remarque.
    if (machine.PixelsPoses.Count > 0 || machine.RectanglesPoses.Count > 0)
        Console.WriteLine($"trace direct non ramasse : {machine.PixelsPoses.Count} pixel(s),"
                          + $" {machine.RectanglesPoses.Count} rectangle(s)");
    Console.WriteLine($"souris : {(machine.SourisPresente ? "presente" : "absente")}, "
                      + $"pointeur {(machine.PointeurVisible ? "visible" : "cache")}, "
                      + $"bloc {(machine.PointeurBloc is { } pb ? pb.ToString("X5") : "aucun")}"
                      + (machine.PointeurBloc is { } pbloc
                         ? machine.SpriteDuBloc(pbloc) is { } sp
                            ? $" ({sp.Width}x{sp.Height}, {sp.Bits} bits)"
                            : " (irresoluble)"
                         : ""));
    Console.WriteLine($"musique : {machine.Son.Lecteur.Etat}");
    Console.WriteLine("opcodes franchis :");
    foreach (var (opc, n) in trace.OpcodeCounts.OrderByDescending(e => e.Value))
        Console.WriteLine($"    {opc:X2} {OpcodeTable.Name(opc),-12} {n,7} x  "
                          + (machine.FallbackOpcodes.Contains(opc) ? "REPLI" : "porté"));

    Console.WriteLine();
    trace.Dump(Console.Out, verbose ? 100_000 : 24);
    steps = total;

    var reads = machine.Memory.UninitialisedReads;
    if (reads.Count > 0)
    {
        Console.WriteLine($"\n  {reads.Count} lecture(s) de memoire jamais ecrite :");
        foreach (var (a, n, what) in reads.Take(10))
            Console.WriteLine($"    {a:X5} ({n} o)  pendant : {what}");
    }

    return steps > 0 ? 0 : 1;
}

// Sans argument, la vue du jeu est le comportement par defaut : MAIN.IO est
// cherche a cote de l'executable, dans le repertoire courant et en remontant
// l'arborescence (master/Ishar/MAIN.IO). Le vieux carre bleu reste sous --demo.
if (demo)
{
    using var game = new Game();
    return game.Init() ? game.Run(maxFrames) : 1;
}

gamePath ??= FindMainIo();
if (gamePath is null)
{
    Console.Error.WriteLine("MAIN.IO introuvable : precisez --game <chemin>.");
    return 2;
}

Console.WriteLine($"MAIN.IO : {gamePath}");
var bootTrace = new Trace
{
    // Une partie jouee, c'est quarante mille pas par seconde : la trace
    // complete remplirait la memoire en une heure. On ne la garde entiere que
    // si ISHAR_TRACE la demande ; sinon la queue suffit au rapport d'arret.
    Limite = Environment.GetEnvironmentVariable("ISHAR_TRACE") is { Length: > 0 } ? 0 : 4096,
};
var vm = Machine.Boot(File.ReadAllBytes(gamePath), bootTrace);
vm.GameDirectory = Path.GetDirectoryName(Path.GetFullPath(gamePath));

// Tic 1 : l'initialisation, hors fenetre — mais par l'ordonnanceur, qui seul
// range le point d'arret du fil principal (IMG:26B2). Il est HORS de la boucle
// de la vue, donc hors de son filet : sans ce try, un arret au tic 1 remonte
// nu, sans rapport et sans queue de trace.
try
{
    if (vm.Schedule(0))
    {
        vm.EnterMain();
        vm.RunTick(50_000);
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"VM : {ex.Message}");
    vm.EcrireRapport(ex, 1);
    return 1;
}

foreach (var n in bootTrace.Notes)
    Console.WriteLine($"  {n}");

using var view = new IsharView(vm, maxFrames > 0);
if (!view.Init())
    return 1;

var codeSortie = view.Run(maxFrames);
EcrireTrace(bootTrace, vm.Layout.ScriptOffset);
Console.WriteLine($"tri d'affichage : {vm.ExAequoTri:N0} ex aequo, {vm.DesordreTri:N0} en desordre,"
                  + $" {vm.ChainesCassees:N0} chaine(s) bouclee(s)");
Console.WriteLine($"budgets de pas epuises : {vm.BudgetsEpuises:N0}");
Console.WriteLine($"enregistrements : {vm.Enregistrements.Pris:N0} pris, "
                  + $"{vm.Enregistrements.Rendus:N0} rendus, crete {vm.Enregistrements.Crete}"
                  + $", {vm.MaillonsAberrants:N0} maillon(s) aberrant(s)");
// La zone des taches, celle qui monte vers le reservoir d'enregistrements
// (§AO). Nes contre rendus dit s'il s'agit d'une fuite ; les trous et leurs
// octets, s'il s'agit d'un emiettement ; la somme des blocs VIVANTS, d'une
// demande qui depasse la place. Les trois se corrigent autrement.
Console.WriteLine($"contextes : {vm.Contextes.Nes:N0} nes, {vm.Contextes.Rendus:N0} rendus, "
                  + $"{vm.Contextes.Reutilises:N0} repris, {vm.Contextes.Libres} trou(s) "
                  + $"de {vm.Contextes.Octets:N0} o, alloc {vm.SondeAlloc:X5}");
var octetsVivants = 0;
foreach (var (e, ctx, awake, pc, nrec, taille) in vm.Tasks())
{
    octetsVivants += taille;
    Console.WriteLine($"    tache {e,3} : contexte {ctx:X5}, {(awake ? "eveillee" : "endormie")}, "
                      + $"PC {pc:X5}, {nrec} enregistrement(s), bloc de {taille} o");
}

Console.WriteLine($"    blocs vivants : {octetsVivants:N0} o");
Console.WriteLine($"compactage de la zone des taches : {vm.CompactagesZone.Fois:N0} fois, "
                  + $"{vm.CompactagesZone.Octets:N0} o repris, {vm.CompactagesZone.Refus} refus");
Console.WriteLine($"morts de taches : {vm.Morts.Par} (4=op_44, 1=op_41, D=op_DE, c=compactage), "
                  + $"{vm.Morts.AuDessus} tueur(s) au-dessus de leur victime");
Console.WriteLine($"hors du fil principal : {vm.HorsFilPrincipal.FinsDeCorps:N0} fin(s) de corps, "
                  + $"{vm.HorsFilPrincipal.CstartsHorsFil:N0} cstart, "
                  + $"{vm.HorsFilPrincipal.CleavesHorsFil:N0} cleave");
Console.WriteLine($"compactage du tas : {vm.Compactages.Fois:N0} decharge(s), "
                  + $"{vm.Compactages.Octets:N0} o repris dont {vm.Compactages.Deplaces:N0} deplaces, "
                  + $"{vm.Compactages.Taches:N0} tache(s) emportee(s), "
                  + $"{vm.Compactages.Lutins:N0}/{vm.Compactages.LutinsVus:N0} lutin(s) recorrige(s), "
                  + $"{vm.Compactages.Recalages:N0} recalage(s) du PC, "
                  + $"{vm.Compactages.Pendus:N0} pointeur(s) pendu(s)");
Console.WriteLine($"modes d'operande franchis : {vm.ModesVus.Count(n => n > 0)} distinct(s),"
                  + $" {vm.ModesVus.Sum():N0} evaluation(s)");
// Le recensement par opcode est tenu a part et ne coute rien : c'est lui, et
// non la trace, qui dit si une partie a emprunte un chemin jamais mesure.
Console.WriteLine("opcodes franchis : "
                  + string.Join(" ", bootTrace.OpcodeCounts.OrderBy(kv => kv.Key)
                      .Select(kv => $"{kv.Key:X2}")));

// Et les COMPTES, par ordre decroissant. Une partie qui rame le dit ici : un
// opcode dont le compte creve le plafond est un script qui tourne a vide. Sans
// les comptes, la liste ne dit que « ce chemin a ete pris », pas « il a ete
// pris deux cents millions de fois ».
Console.WriteLine($"total {bootTrace.Total:N0} pas — les plus frequents :");
foreach (var (op, n) in bootTrace.OpcodeCounts.OrderByDescending(kv => kv.Value).Take(12))
    Console.WriteLine($"    {op:X2} {OpcodeTable.Name(op),-10} {n,14:N0}"
                      + $"   {100.0 * n / Math.Max(1, bootTrace.Total),5:F1} %");
return codeSortie;

/// <summary>Grave un flux monophonique 16 bits dans un fichier WAV.</summary>
// ISHAR_TRACE=<fichier> : « decalage-dans-le-script, opcode », le seul format
// comparable avec un autre interprete — les adresses absolues, elles, dependent
// de la disposition memoire de chacun. Les deux chemins d'execution l'ecrivent :
// la famille du contact (IMG:4BDD) ne se franchit qu'avec une souris, donc dans
// la vue SDL, pas sous --boot.
static void EcrireTrace(Trace trace, int origine)
{
    if (Environment.GetEnvironmentVariable("ISHAR_TRACE") is not { Length: > 0 } sortie)
        return;

    using var w = new StreamWriter(sortie);
    foreach (var (pc, opc, txt) in trace.Instructions)
    {
        // Une ligne par pas : les textes qui portent une chaine du jeu peuvent
        // contenir des sauts de ligne, qui casseraient le format.
        var propre = txt.Replace('\n', ' ').Replace('\r', ' ');
        w.WriteLine($"{pc - origine:x6} {opc:x2} {OpcodeTable.Name(opc)} {propre}");
    }

    Console.WriteLine($"trace normalisee : {trace.Instructions.Count} pas -> {sortie}");
}

static void EcrireWav(string chemin, List<short> pcm, int frequence)
{
    using var f = File.Create(chemin);
    using var w = new BinaryWriter(f);
    var octets = pcm.Count * 2;
    w.Write("RIFF"u8); w.Write(36 + octets); w.Write("WAVE"u8);
    w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
    w.Write(frequence); w.Write(frequence * 2); w.Write((short)2); w.Write((short)16);
    w.Write("data"u8); w.Write(octets);
    foreach (var v in pcm)
        w.Write(v);
}

static string? FindMainIo()
{
    var roots = new List<string> { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
    foreach (var start in roots)
    {
        for (var dir = start; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            foreach (var sub in new[] { "MAIN.IO", "master/Ishar/MAIN.IO", "Ishar/master/Ishar/MAIN.IO" })
            {
                var p = Path.Combine(dir, sub);
                if (File.Exists(p))
                    return p;
            }
        }
    }

    return null;
}

static void PrintUsage()
{
    Console.WriteLine("Usage : Ishar [--frames N] | --verify-io <rép> [--reference <rép>] [-v]");
    Console.WriteLine("        Ishar --export-png <rép> [--out <rép>] [--palette <fichier.IO>[#bloc]] [-v]");
    Console.WriteLine("        Ishar --verify-png <rép> --source <rép> [--facteur N] [-v]");
    Console.WriteLine();
    Console.WriteLine("  --frames N        affiche N images puis quitte (test automatisé, sans interaction)");
    Console.WriteLine("  --verify-io <rép> décompresse tous les .IO du répertoire et contrôle le résultat");
    Console.WriteLine("  --vm-info         contrôle la table des modes du décodeur d'opérandes");
    Console.WriteLine("  --reference <rép> compare octet à octet avec des sorties de référence");
    Console.WriteLine("  --export-png <rép> sort en PNG indexé tous les blocs graphiques des .IO");
    Console.WriteLine("  --out <rép>       destination de l'export (défaut : ./png)");
    Console.WriteLine("  --palette <f.IO>  ressource dont les palettes colorent celles qui n'en ont pas");
    Console.WriteLine("                    <f.IO>#<bloc> pour n'en retenir qu'une");
    Console.WriteLine("  --verify-png <rép> relit les PNG et vérifie qu'ils rendent l'octet exact du bloc");
    Console.WriteLine("  --source <rép>    les .IO auxquels --verify-png compare");
    Console.WriteLine("  --facteur N       échelle attendue des PNG contrôlés (défaut : 1)");
    Console.WriteLine("  -v, --verbose     détaille chaque fichier");
    Console.WriteLine("  -h, --help        affiche cette aide");
}
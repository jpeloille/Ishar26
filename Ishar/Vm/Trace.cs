namespace Ishar.Vm;

/// <summary>
/// Journal d'exécution de la machine virtuelle.
/// </summary>
/// <remarks>
/// C'est le livrable qui remplace le désassembleur statique : la liste ordonnée
/// des opcodes réellement franchis, avec le point et la raison de l'arrêt. Là où
/// le modèle statique devait deviner, la trace constate.
/// </remarks>
public sealed class Trace
{
    private readonly List<(int Pc, byte Op, string Text)> _instructions = [];
    private readonly List<string> _notes = [];
    private readonly int[] _parOpcode = new int[256];

    /// <summary>
    /// Nombre d'instructions retenues, ou <c>0</c> pour toutes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La trace était SANS BORNE, et toujours active. Une exécution de mesure
    /// — vingt mille tics — y met quinze millions d'entrées, chacune avec sa
    /// chaîne formatée : c'est déjà lourd, mais cela tient. Une PARTIE JOUÉE,
    /// elle, tourne à cinquante tics par seconde, soit près de quarante mille
    /// pas par seconde et cent quarante millions par heure. Le tableau finit
    /// par occuper des gigaoctets, la machine pagine, et le jeu se fige — ou
    /// s'arrête sur un manque de mémoire.
    /// </para>
    /// <para>
    /// Le défaut n'était pas visible tant que personne ne jouait longtemps :
    /// aucune exécution de mesure ne dépasse vingt mille tics. Il ne se voyait
    /// donc ni au différentiel, ni aux planches-contact, ni au test d'or.
    /// </para>
    /// <para>
    /// Par défaut on ne garde que la queue — de quoi faire un rapport d'arrêt.
    /// Le compte par opcode, lui, reste EXACT : il est tenu à part, dans un
    /// tableau de 256 entiers que le bornage n'atteint pas.
    /// </para>
    /// </remarks>
    public int Limite { get; set; }

    /// <summary>Nombre total d'instructions franchies, bornage compris.</summary>
    public long Total { get; private set; }

    /// <summary>Instructions retenues, dans l'ordre.</summary>
    public IReadOnlyList<(int Pc, byte Op, string Text)> Instructions => _instructions;

    /// <summary>Remarques d'initialisation et de diagnostic.</summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>Adresse de l'arrêt, si l'exécution s'est arrêtée.</summary>
    public int? StopPc { get; private set; }

    /// <summary>Raison de l'arrêt.</summary>
    public string? StopReason { get; private set; }

    /// <summary>Compte les occurrences de chaque opcode franchi.</summary>
    public IReadOnlyDictionary<byte, int> OpcodeCounts
    {
        get
        {
            var d = new Dictionary<byte, int>();
            for (var op = 0; op < 256; op++)
                if (_parOpcode[op] > 0)
                    d[(byte)op] = _parOpcode[op];

            return d;
        }
    }

    /// <summary>
    /// Le tic en cours, posé par l'ordonnanceur. Les remarques en sont
    /// préfixées : sans lui, on ne peut que deviner la durée d'une scène
    /// d'après des captures d'écran.
    /// </summary>
    public int Tick { get; set; }

    /// <summary>Temps de jeu écoulé, en secondes — le tic n'a de sens qu'avec lui.</summary>
    public double Seconds { get; set; }

    /// <summary>Enregistre une remarque, datée du tic et du temps de jeu.</summary>
    public void Note(string message) =>
        _notes.Add($"[tic {Tick,5} = {Seconds,7:F2} s] {message}");

    /// <summary>Enregistre une instruction franchie.</summary>
    public void Instruction(int pc, byte op, string text)
    {
        Total++;
        _parOpcode[op]++;
        _instructions.Add((pc, op, text));

        // Au-dela de la limite on retire par tranches : un `RemoveRange` par
        // instruction recopierait tout le tableau a chaque pas.
        if (Limite > 0 && _instructions.Count > Limite + Limite / 2)
            _instructions.RemoveRange(0, _instructions.Count - Limite);
    }

    /// <summary>Enregistre l'arrêt de l'exécution.</summary>
    public void Stop(int pc, string reason)
    {
        StopPc = pc;
        StopReason = reason;
    }

    /// <summary>Affiche la trace : remarques, N dernières instructions, arrêt.</summary>
    public void Dump(TextWriter w, int tail = 24)
    {
        foreach (var n in _notes)
            w.WriteLine($"  {n}");

        if (_notes.Count > 0)
            w.WriteLine();

        w.WriteLine($"  {Total} instruction(s) franchie(s)"
                    + (Limite > 0 ? $", {_instructions.Count} retenue(s)" : ""));
        if (_instructions.Count > 0)
        {
            var from = Math.Max(0, _instructions.Count - tail);
            if (from > 0 || Total > _instructions.Count)
                w.WriteLine($"  ... {Total - _instructions.Count + from} instruction(s) omise(s)");

            for (var i = from; i < _instructions.Count; i++)
            {
                var (pc, _, text) = _instructions[i];
                w.WriteLine($"    {pc:X5}  {text}");
            }
        }

        if (StopPc is not null)
            w.WriteLine($"\n  ARRET en {StopPc:X5} : {StopReason}");
    }
}

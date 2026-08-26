namespace Ishar.Vm;

/// <summary>L'appareil sonore, tel que <c>ss:[0x2890]</c> le désigne.</summary>
public enum Sonorisation
{
    /// <summary>Aucun — lettre <c>N</c>.</summary>
    Aucun = 0,

    /// <summary>Haut-parleur interne — lettre <c>I</c>. Une voix carrée sur le canal 2 du PIT.</summary>
    HautParleur = 1,

    /// <summary>AdLib — lettre <c>A</c>. Synthèse FM sur l'OPL2, ports <c>0x388</c>/<c>0x389</c>.</summary>
    Adlib = 2,

    /// <summary>
    /// Sound Blaster — lettres <c>B</c>, <c>C</c>, <c>G</c>. La carte porte un
    /// OPL compatible AdLib pour les tons, mais joue les sons numérisés par
    /// <b>DMA en huit bits pleins</b>, mixés à 12 kHz.
    /// </summary>
    SoundBlaster = 3,
}

/// <summary>
/// Les réglages d'installation, lus dans <c>START.STP</c>.
/// </summary>
/// <remarks>
/// <para>
/// Le fichier fait quatorze octets, sept couples <c>lettre + valeur</c>. Le
/// défaut est bâti dans l'exécutable, en <c>IMG:140EE</c> : <c>RBVVSBP1J1M1KA</c>.
/// Celui livré avec ce jeu est <c>RBVVSAP1J0M1KA</c> — même chose, sauf le son
/// (<c>A</c> au lieu de <c>B</c>) et la manette (absente).
/// </para>
/// <para>
/// Le lecteur d'origine n'analyse pas des couples : il indexe des positions
/// fixes, ce que l'on reproduit.
/// </para>
/// <code>
/// [5]    lettre du son     (IMG:14CA6)
/// [7]    chiffre — 0x31    -> cs:[0x66A]  (IMG:14D09)
/// [0x0D] lettre du clavier (IMG:14D27)
/// </code>
/// </remarks>
public sealed record Reglages(Disposition Clavier, Sonorisation Son)
{
    /// <summary>Les réglages par défaut, ceux que porte l'exécutable.</summary>
    public static readonly Reglages Defaut = new(Disposition.Azerty, Sonorisation.SoundBlaster);

    /// <summary>Position de la lettre du son dans le fichier.</summary>
    private const int PositionSon = 5;

    /// <summary>Position de la lettre du clavier.</summary>
    private const int PositionClavier = 0x0D;

    /// <summary>
    /// Analyse le contenu de <c>START.STP</c>. Rend le défaut si le fichier est
    /// trop court ou absent.
    /// </summary>
    public static Reglages Lire(ReadOnlySpan<byte> contenu)
    {
        if (contenu.Length <= PositionClavier)
            return Defaut;

        // IMG:14D27 — trois dispositions, désignées par leur initiale.
        var clavier = (char)contenu[PositionClavier] switch
        {
            'A' => Disposition.Azerty,      // cs:[0x574] = 0
            'Q' => Disposition.Qwerty,      // cs:[0x574] = 1
            'Z' => Disposition.Qwertz,      // cs:[0x574] = 2
            _ => Disposition.Azerty,
        };

        // IMG:14CA6 puis IMG:15755 — la lettre donne cs:[0x5FC], qui donne
        // ss:[0x2890]. Le tableau composé des deux :
        //
        //   I -> 0 -> 1   haut-parleur interne
        //   A -> 1 -> 2   AdLib
        //   B -> 2 -> 3   Sound Blaster
        //   G -> 4 -> 3   Gravis   ) le `jmp` de IMG:15781 saute la branche
        //   C -> 4 -> 3   Covox    ) qui les aurait distingués
        //   N -> 3 -> 0   aucun
        var son = (char)contenu[PositionSon] switch
        {
            'I' => Sonorisation.HautParleur,
            'A' => Sonorisation.Adlib,
            'N' => Sonorisation.Aucun,
            'B' or 'C' or 'G' => Sonorisation.SoundBlaster,
            _ => Sonorisation.SoundBlaster,
        };

        return new Reglages(clavier, son);
    }

    /// <summary>Lit <c>START.STP</c> à côté du jeu ; rend le défaut s'il manque.</summary>
    public static Reglages Charger(string? repertoire)
    {
        if (repertoire is null)
            return Defaut;

        var chemin = Directory.EnumerateFiles(repertoire)
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), "START.STP",
                                               StringComparison.OrdinalIgnoreCase));

        return chemin is null ? Defaut : Lire(File.ReadAllBytes(chemin));
    }

    /// <summary>Un résumé lisible, pour la trace d'amorçage.</summary>
    public string Decrire() => $"reglages : clavier {Clavier}, son {Son}";
}

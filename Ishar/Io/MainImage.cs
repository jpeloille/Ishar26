namespace Ishar.Io;

/// <summary>
/// Disposition mémoire de la machine virtuelle, calculée par la branche
/// « variante 0 » du chargeur — <c>IMG:076CF</c>.
/// </summary>
/// <remarks>
/// <para>
/// Les 16 octets supplémentaires de l'en-tête du script principal ne sont pas des
/// paramètres de codec : ce sont huit mots qui décrivent l'image mémoire de la VM.
/// Pour <c>MAIN.IO</c> ils valent <c>[60, 50, 2304, 61, 24000, 0, 500, 0]</c>.
/// </para>
/// <para>
/// Toutes les tailles ci-dessous sont lues dans le désassemblage, pas devinées.
/// Les arrondis sont ceux du code d'origine : <c>(v &gt;&gt; 4) + 1</c> convertit un
/// nombre d'octets en paragraphes, <c>((v &gt;&gt; 2) + 1) &lt;&lt; 4</c> arrondit
/// <c>v * 4</c> au paragraphe supérieur.
/// </para>
/// </remarks>
public sealed class MainImage
{
    /// <summary>Taille d'un paragraphe x86, en octets.</summary>
    public const int Paragraph = 16;

    /// <summary>Taille d'une entrée de la table d'objets (<c>IMG:07710</c> : <c>mov bx,6 / mul bx</c>).</summary>
    public const int ObjectEntrySize = 6;

    /// <summary>Facteur appliqué au sixième mot (<c>IMG:07752</c> : <c>mov dl,0x26</c>).</summary>
    public const int RecordSize = 0x26;

    private MainImage(ushort[] words, int baseOffset)
    {
        Words = words;
        BaseOffset = baseOffset;
    }

    /// <summary>Les huit mots tels que lus dans l'en-tête.</summary>
    public ushort[] Words { get; }

    /// <summary>
    /// Offset de base de l'image, <c>ss:[0x0B90]</c> à l'exécution (<c>IMG:076E6</c>).
    /// Nul dans un modèle plat, où le segment de base marque l'origine.
    /// </summary>
    public int BaseOffset { get; }

    // -- les huit mots, nommés d'après l'usage qu'en fait IMG:076CF ------------

    /// <summary>Mot 0 — dimensionne la zone d'en-tête (<c>IMG:076F5</c>). Vaut 60.</summary>
    public ushort HeaderSlotCount => Words[0];

    /// <summary>Mot 1 — nombre d'entrées de la table d'objets (<c>IMG:07708</c>). Vaut 50.</summary>
    public ushort ObjectCount => Words[1];

    /// <summary>Mot 2 — poids faible de la taille totale (<c>IMG:07785</c>). Vaut 2304.</summary>
    public ushort TotalSizeLow => Words[2];

    /// <summary>Mot 3 — son quartet bas est le poids fort de la taille totale (<c>IMG:0778A</c>). Vaut 61.</summary>
    public ushort TotalSizeHigh => Words[3];

    /// <summary>Mot 4 — taille de la zone d'état, en octets (<c>IMG:0772C</c>). Vaut 24000.</summary>
    public ushort StateSize => Words[4];

    /// <summary>Mot 6 — nombre d'enregistrements de <see cref="RecordSize"/> octets (<c>IMG:07747</c>). Vaut 500.</summary>
    public ushort RecordCount => Words[6];

    // -- disposition ----------------------------------------------------------

    /// <summary>
    /// Zone d'en-tête, <c>ss:[0x0BD0]</c>. Taille <c>((mot0 &gt;&gt; 2) + 1) &lt;&lt; 4</c>
    /// — soit <c>mot0 * 4</c> arrondi au paragraphe (<c>IMG:076F5..07702</c>).
    /// </summary>
    public int HeaderAreaOffset => BaseOffset;

    /// <summary>Taille de la zone d'en-tête : 256 octets pour <c>MAIN.IO</c>.</summary>
    public int HeaderAreaSize => ((HeaderSlotCount >> 2) + 1) << 4;

    /// <summary>
    /// Table d'objets, <c>ss:[0x0BD2]</c>. C'est <b>la</b> table que l'ordonnanceur
    /// prend pour base : <c>IMG:02637</c> fait <c>mov si, ss:[0x0BD2]</c>.
    /// </summary>
    public int ObjectTableOffset => HeaderAreaOffset + HeaderAreaSize;

    /// <summary>Taille de la table d'objets : <c>mot1 * 6</c>, soit 300 octets.</summary>
    public int ObjectTableSize => ObjectCount * ObjectEntrySize;

    /// <summary>Fin de la table d'objets, <c>ss:[0x0BD4]</c> et <c>ss:[0x0BD8]</c>.</summary>
    public int ObjectTableEnd => ObjectTableOffset + ObjectTableSize;

    /// <summary>
    /// Zone d'état, <c>ss:[0x0BE2]</c> : <c>(mot4 &gt;&gt; 4) + 1</c> paragraphes
    /// depuis l'origine (<c>IMG:0772C..0773A</c>). 1501 paragraphes pour <c>MAIN.IO</c>.
    /// </summary>
    public int StateParagraphs => (StateSize >> 4) + 1;

    /// <summary>
    /// Zone d'enregistrements : <c>((mot6 + 3) * 0x26 &gt;&gt; 4) + 1</c> paragraphes
    /// (<c>IMG:07747..0775E</c>). 1195 paragraphes pour <c>MAIN.IO</c>.
    /// </summary>
    public int RecordParagraphs => (((RecordCount + 3) * RecordSize) >> 4) + 1;

    /// <summary>
    /// <b>Origine du bytecode</b>, en paragraphes depuis la base de l'image :
    /// <see cref="StateParagraphs"/> + <see cref="RecordParagraphs"/>.
    /// </summary>
    /// <remarks>
    /// <c>IMG:07760</c> additionne les deux, range le résultat en <c>ss:[0x0BC6]</c>,
    /// <c>ss:[0x0BCA]</c> et dans <c>ds</c> ; <c>ss:[0x0BC8]</c> reçoit 0. C'est le
    /// <c>ds:dx</c> que <c>IMG:07801</c> passe ensuite au codec : la charge utile
    /// est décompressée là, à l'offset zéro de ce segment.
    /// 2696 paragraphes pour <c>MAIN.IO</c>, soit l'octet 43 136.
    /// </remarks>
    public int ScriptParagraphs => StateParagraphs + RecordParagraphs;

    /// <summary>Origine du bytecode, en octets depuis la base de l'image.</summary>
    public int ScriptOffset => ScriptParagraphs * Paragraph;

    /// <summary>
    /// Taille totale réclamée, en octets : <c>(mot3 &amp; 0xF) &lt;&lt; 16 | mot2</c>
    /// (<c>IMG:07785..077A6</c>), comparée à la limite <c>ss:[0x0B96]</c>.
    /// 854 272 octets pour <c>MAIN.IO</c>.
    /// </summary>
    public int TotalSize => ((TotalSizeHigh & 0xF) << 16) | TotalSizeLow;

    /// <summary>Calcule la disposition à partir d'un fichier <c>.IO</c> de variante 0.</summary>
    /// <param name="file">Le fichier complet, en-tête compris.</param>
    /// <param name="baseOffset">Offset de base ; zéro dans un modèle plat.</param>
    /// <exception cref="InvalidOperationException">Le fichier n'est pas le script principal.</exception>
    public static MainImage From(ReadOnlySpan<byte> file, int baseOffset = 0)
    {
        var header = IoHeader.Read(file);
        if (!header.IsMainScript)
            throw new InvalidOperationException(
                $"variante {header.Variant} : seul le script principal porte une disposition mémoire");

        return new MainImage(header.ReadMainLayout(file), baseOffset);
    }

    /// <summary>Résumé lisible de la disposition, pour la trace et les contrôles.</summary>
    public string Describe() => string.Join(Environment.NewLine,
        $"mots            : [{string.Join(", ", Words)}]",
        $"zone d'en-tete  : {HeaderAreaOffset,7} .. {HeaderAreaOffset + HeaderAreaSize,-7} ({HeaderAreaSize} o)",
        $"table d'objets  : {ObjectTableOffset,7} .. {ObjectTableEnd,-7} ({ObjectCount} x {ObjectEntrySize} = {ObjectTableSize} o)",
        $"zone d'etat     : {StateParagraphs} paragraphes ({StateSize} o declares)",
        $"enregistrements : {RecordParagraphs} paragraphes (({RecordCount}+3) x {RecordSize})",
        $"bytecode        : paragraphe {ScriptParagraphs}, octet {ScriptOffset}",
        $"taille totale   : {TotalSize} o reclames");
}

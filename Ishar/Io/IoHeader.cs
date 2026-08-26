namespace Ishar.Io;

/// <summary>
/// En-tête d'un fichier <c>.IO</c>, lu par <c>IMG:078F9</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>IMG:07911</c> lit <b>exactement 6 octets</b> dans <c>ss:0x2480</c> — c'est tout
/// l'en-tête commun :
/// </para>
/// <code>
/// offset 0  u24 LE  taille déclarée, en-tête compris (IMG:07956 : sub cx,6)
/// offset 3  u8      drapeau
/// offset 4  u16 LE  variante
/// </code>
/// <para>
/// Le drapeau n'est jamais comparé à <c>0xA1</c>. Le test réel est en deux temps
/// (§7) : <c>IMG:07943</c> efface le bit 0 (<c>and ah,0FE</c>), puis <c>IMG:07951</c>
/// teste le bit 7 — à zéro, le fichier est stocké. Le choix du codec se fait ensuite
/// sur le quartet haut, en <c>IMG:07A30</c>.
/// </para>
/// <para>
/// Quand la variante vaut 0, <c>IMG:07924</c> branche en <c>IMG:076CF</c> qui lit
/// 16 octets de plus : l'en-tête fait alors 22 octets. C'est le cas de
/// <c>MAIN.IO</c>, seul fichier dans ce cas.
/// </para>
/// </remarks>
/// <param name="DeclaredSize">Taille déclarée, <b>en-tête compris</b>.</param>
/// <param name="RawFlag">Octet de drapeau tel qu'il figure dans le fichier.</param>
/// <param name="Variant">Mot de variante : 1 partout, 0 pour <c>MAIN.IO</c>.</param>
public readonly record struct IoHeader(int DeclaredSize, byte RawFlag, ushort Variant)
{
    /// <summary>Drapeau après effacement du bit 0 (<c>IMG:07943</c> : <c>and ah,0FE</c>).</summary>
    public byte MaskedFlag => (byte)(RawFlag & 0xFE);

    /// <summary>Le bit 7 du drapeau masqué (<c>IMG:07951</c> : <c>jns</c>).</summary>
    public bool IsCompressed => (MaskedFlag & 0x80) != 0;

    /// <summary>Le script principal, seul fichier en variante 0.</summary>
    public bool IsMainScript => Variant == 0;

    /// <summary>6 octets, ou 22 pour le script principal.</summary>
    public int HeaderSize => IsMainScript ? IoArchive.MainHeaderSize : IoArchive.CommonHeaderSize;

    /// <summary>Taille utile, en-tête déduit.</summary>
    public int PayloadSize => DeclaredSize - HeaderSize;

    /// <summary>Lit l'en-tête au début d'un fichier <c>.IO</c>.</summary>
    /// <exception cref="InvalidDataException">Le fichier est plus court que son en-tête.</exception>
    public static IoHeader Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < IoArchive.CommonHeaderSize)
            throw new InvalidDataException($"fichier de {file.Length} octets, en-tête incomplet");

        var size = file[0] | (file[1] << 8) | (file[2] << 16);
        var header = new IoHeader(size, file[3], (ushort)(file[4] | (file[5] << 8)));

        if (file.Length < header.HeaderSize)
            throw new InvalidDataException(
                $"variante {header.Variant} attend {header.HeaderSize} octets d'en-tête, "
                + $"fichier de {file.Length}");

        if (header.PayloadSize < 0)
            throw new InvalidDataException($"taille déclarée {size} inférieure à l'en-tête");

        return header;
    }

    /// <summary>
    /// Les huit mots supplémentaires du script principal (<c>IMG:076CF</c>).
    /// </summary>
    /// <remarks>
    /// Ce ne sont pas des paramètres de codec mais la description de l'image mémoire
    /// de la VM : <c>IMG:07710</c> multiplie un champ par 6, <c>IMG:07752</c> un autre
    /// par <c>0x26</c> (38), un troisième est converti en paragraphes. Pour
    /// <c>MAIN.IO</c> ils valent <c>[60, 50, 2304, 61, 24000, 0, 500, 0]</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Le fichier n'est pas le script principal.</exception>
    public ushort[] ReadMainLayout(ReadOnlySpan<byte> file)
    {
        if (!IsMainScript)
            throw new InvalidOperationException("seule la variante 0 porte ces 16 octets");

        var words = new ushort[8];
        for (var i = 0; i < words.Length; i++)
        {
            var o = IoArchive.CommonHeaderSize + 2 * i;
            words[i] = (ushort)(file[o] | (file[o + 1] << 8));
        }

        return words;
    }
}

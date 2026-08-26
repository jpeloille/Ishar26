namespace Ishar.Vm;

/// <summary>
/// Mémoire de la machine virtuelle : un tableau plat d'octets, adressé par des
/// offsets 16 bits <b>signés</b>.
/// </summary>
/// <remarks>
/// <para>
/// Le modèle est imposé par le code d'origine, pas choisi par commodité.
/// La VM adresse son état par <c>es:bp</c> avec des déplacements <b>négatifs</b> —
/// <c>es:[bp-0x0A]</c> est le pointeur de pile de la VM, <c>es:[bp-0x14]</c> le
/// pointeur vers le bloc de script, <c>es:[bp-0x24]</c> un octet d'état — et une
/// variable tableau porte ses métadonnées <b>immédiatement avant</b> ses données :
/// <c>es:[bp+di-1]</c> est le nombre de dimensions, <c>[bp+di-2]</c> le début de la
/// table des pas, parcourue à reculons (<c>IMG:06C2E</c>, FINDINGS §12).
/// </para>
/// <para>
/// Un graphe d'objets ne sait pas exprimer ça. Revenir sur ce choix plus tard
/// signifierait réécrire les 249 gestionnaires.
/// </para>
/// <para>
/// Les segments sont réduits à des offsets linéaires : <c>seg:off</c> vaut
/// <c>seg * 16 + off</c>. C'est la même réduction que celle qui a permis de
/// cartographier l'image dépaquetée, qui déborde d'un segment de 64 Ko.
/// </para>
/// </remarks>
public sealed class VmMemory
{
    private readonly byte[] _bytes;
    private readonly bool[]? _written;
    private readonly List<(int Address, int Length, string What)> _uninitialised = [];

    /// <summary>Alloue une image de <paramref name="size"/> octets, à zéro.</summary>
    /// <param name="size">Taille de l'image.</param>
    /// <param name="instrumented">
    /// Suit les octets jamais écrits et signale toute lecture qui en dépend.
    /// C'est l'outil de diagnostic : plusieurs champs de la VM ne sont renseignés
    /// que par du code non encore porté, et une lecture non initialisée les
    /// désigne précisément, avec leur adresse.
    /// </param>
    public VmMemory(int size, bool instrumented = false)
    {
        if (size <= 0)
            throw new ArgumentOutOfRangeException(nameof(size));

        _bytes = new byte[size];
        _written = instrumented ? new bool[size] : null;
    }

    /// <summary>Lectures d'octets jamais écrits, dans l'ordre où elles se sont produites.</summary>
    public IReadOnlyList<(int Address, int Length, string What)> UninitialisedReads => _uninitialised;

    /// <summary>Étiquette apposée aux prochaines lectures non initialisées.</summary>
    public string Context { get; set; } = "";

    private void Note(int address, int length)
    {
        if (_written is null)
            return;

        for (var k = 0; k < length; k++)
            if (address + k < _written.Length && !_written[address + k])
            {
                if (_uninitialised.Count < 64)
                    _uninitialised.Add((address, length, Context));
                return;
            }
    }

    private void Mark(int address, int length)
    {
        if (_written is null)
            return;

        for (var k = 0; k < length && address + k < _written.Length; k++)
            _written[address + k] = true;
    }

    /// <summary>Vrai si l'octet a été écrit au moins une fois depuis l'allocation.</summary>
    public bool IsWritten(int address) => _written is null || _written[address];

    /// <summary>Taille totale de l'image.</summary>
    public int Size => _bytes.Length;

    /// <summary>Accès direct, pour les copies en masse et le chargement des ressources.</summary>
    public Span<byte> Span => _bytes;

    /// <summary>Vue en lecture seule sur une plage.</summary>
    public ReadOnlySpan<byte> Slice(int offset, int length) => _bytes.AsSpan(offset, length);

    /// <summary>
    /// Déplace un bloc d'octets, zones chevauchantes comprises — le corps du
    /// compactage du tas (<c>IMG:837D</c>).
    /// </summary>
    public void Deplacer(int destination, int source, int longueur)
    {
        if (longueur <= 0)
            return;

        Array.Copy(_bytes, source, _bytes, destination, longueur);
        if (_written is not null)
            Array.Copy(_written, source, _written, destination, longueur);
    }

    /// <summary>Convertit un pointeur <c>seg:off</c> en offset linéaire.</summary>
    public static int Linear(ushort segment, ushort offset) => segment * 16 + offset;

    // -- lecture --------------------------------------------------------------

    /// <summary>Lit un octet non signé.</summary>
    public byte ReadByte(int address)
    {
        Check(address, 1);
        Note(address, 1);
        return _bytes[address];
    }

    /// <summary>Lit un octet signé — les immédiats du mode <c>00</c> passent par <c>cwde</c>.</summary>
    public sbyte ReadSByte(int address) => (sbyte)ReadByte(address);

    /// <summary>Lit un mot de 16 bits, petit-boutiste.</summary>
    public ushort ReadWord(int address)
    {
        var a = Check(address, 2);
        Note(a, 2);
        return (ushort)(_bytes[a] | (_bytes[a + 1] << 8));
    }

    /// <summary>Lit un mot de 16 bits signé — la VM compare et calcule en signé.</summary>
    public short ReadShort(int address) => (short)ReadWord(address);

    /// <summary>Un mot long, octets de poids faible d'abord.</summary>
    public int ReadDWord(int address) => ReadWord(address) | (ReadWord(address + 2) << 16);

    /// <summary>
    /// Lit un pointeur lointain <c>off:seg</c> et le réduit à un offset linéaire.
    /// C'est ce que fait <c>lds si, ptr es:[bp-0x14]</c> (<c>IMG:02667</c>) :
    /// l'offset d'abord, le segment ensuite.
    /// </summary>
    public int ReadFarPointer(int address)
    {
        var offset = ReadWord(address);
        var segment = ReadWord(address + 2);
        return Linear(segment, offset);
    }

    /// <summary>Lit une chaîne terminée par zéro, sans consommer le terminateur.</summary>
    public string ReadCString(int address)
    {
        var end = address;
        while (end < _bytes.Length && _bytes[end] != 0)
            end++;

        if (end >= _bytes.Length)
            throw new InvalidDataException($"chaîne non terminée en {address:X5}");

        // Les chaînes du jeu sont en Latin-1 : accents français, allemands, italiens.
        return System.Text.Encoding.Latin1.GetString(_bytes, address, end - address);
    }

    /// <summary>Longueur d'une chaîne terminée par zéro, terminateur compris.</summary>
    public int CStringLength(int address)
    {
        var end = address;
        while (end < _bytes.Length && _bytes[end] != 0)
            end++;

        return end - address + 1;
    }

    // -- écriture -------------------------------------------------------------

    /// <summary>Écrit un octet.</summary>
    public void WriteByte(int address, byte value)
    {
        Check(address, 1);
        _bytes[address] = value;
        Mark(address, 1);
    }

    /// <summary>Écrit un mot de 16 bits, petit-boutiste.</summary>
    /// <summary>
    /// Un observateur d'écriture, pour prendre sur le fait celui qui abîme une
    /// structure. Rendu nul dès qu'il a parlé.
    /// </summary>
    /// <remarks>
    /// Le réservoir d'enregistrements se perdait parce qu'un <c>+4</c> recevait
    /// une valeur qui n'était pas un enregistrement. Compter ne suffisait plus
    /// et border non plus : il fallait savoir QUI écrit. La pile d'appel le
    /// dit d'un coup, là où le raisonnement tournait en rond.
    /// </remarks>
    public Action<int, ushort>? Guet { get; set; }

    public void WriteWord(int address, ushort value)
    {
        Guet?.Invoke(address, value);
        var a = Check(address, 2);
        _bytes[a] = (byte)value;
        _bytes[a + 1] = (byte)(value >> 8);
        Mark(a, 2);
    }

    /// <summary>Copie une plage dans l'image.</summary>
    public void Write(int address, ReadOnlySpan<byte> data)
    {
        Check(address, data.Length);
        data.CopyTo(_bytes.AsSpan(address));
        Mark(address, data.Length);
    }

    private int Check(int address, int length)
    {
        if (address < 0 || address + length > _bytes.Length)
            throw new IndexOutOfRangeException(
                $"accès hors image : {address:X5} + {length} (taille {_bytes.Length:X5})");

        return address;
    }
}

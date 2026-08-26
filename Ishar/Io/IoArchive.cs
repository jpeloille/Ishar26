namespace Ishar.Io;

/// <summary>
/// Lecture des fichiers <c>.IO</c> d'Ishar 1 : en-tête et décompression.
/// </summary>
/// <remarks>
/// Tout ce qui suit est lu dans <c>START.EXE</c> dépaqueté (voir
/// <c>master/re/FINDINGS.md</c> §7 et §8) — aucune exécution du binaire d'origine :
/// <list type="table">
///   <item><term>IMG:078F9</term><description>chargement : lit l'en-tête de 6 octets, teste le drapeau</description></item>
///   <item><term>IMG:079E9</term><description>aiguillage de codec : <c>(drapeau &amp; 0xF0) == 0xA0</c> → <c>sub_7B85</c></description></item>
///   <item><term>IMG:07B85</term><description>le codec : table de largeurs, littéraux, correspondances</description></item>
///   <item><term>IMG:07CBF</term><description>test de fin : pointeur de sortie contre la fin calculée</description></item>
///   <item><term>IMG:07CEB</term><description><c>getbits</c> — poids fort d'abord, mots de 16 bits gros-boutistes</description></item>
/// </list>
/// </remarks>
public static class IoArchive
{
    /// <summary>Taille de l'en-tête commun, lu par <c>IMG:07911</c> (<c>mov cx,6</c>).</summary>
    public const int CommonHeaderSize = 6;

    /// <summary>
    /// En-tête du script principal. Quand le mot de variante vaut 0, <c>IMG:07924</c>
    /// branche en <c>IMG:076CF</c> qui lit 16 octets de plus : l'en-tête fait 22 octets.
    /// </summary>
    public const int MainHeaderSize = 22;

    /// <summary>Nombre de largeurs de champ embarquées en tête de charge utile (<c>IMG:07BC2</c>).</summary>
    public const int WidthTableSize = 8;

    /// <summary>Résultat de la lecture d'un fichier <c>.IO</c>.</summary>
    /// <param name="Data">Charge utile décompressée, tronquée à la taille déclarée.</param>
    /// <param name="Header">En-tête tel que lu dans le fichier.</param>
    /// <param name="BytesConsumed">
    /// Octets de flux consommés par le codec, en partant du début de la charge utile.
    /// Nul pour un fichier stocké. Sert au contrôle de conformité.
    /// </param>
    public readonly record struct IoFile(byte[] Data, IoHeader Header, int BytesConsumed);

    /// <summary>Lit et, si besoin, décompresse un fichier <c>.IO</c> complet.</summary>
    /// <exception cref="NotSupportedException">Le fichier emploie le codec en ligne (<c>IMG:07A3A</c>).</exception>
    /// <exception cref="InvalidDataException">Le fichier est tronqué ou son en-tête est incohérent.</exception>
    public static IoFile Load(ReadOnlySpan<byte> file)
    {
        var header = IoHeader.Read(file);
        var payload = file[header.HeaderSize..];

        // IMG:07951 — le bit 7 du drapeau masqué distingue stocké et compressé.
        if (!header.IsCompressed)
            return new IoFile(payload[..header.PayloadSize].ToArray(), header, 0);

        // IMG:07A30 — le choix du codec se fait sur le quartet haut. Le bloc en
        // ligne de IMG:07A3A traite d'autres drapeaux ; aucun .IO d'Ishar 1 ne
        // l'emprunte, on ne l'implémente donc pas à l'aveugle.
        if ((header.MaskedFlag & 0xF0) != 0xA0)
            throw new NotSupportedException(
                $"codec en ligne, drapeau {header.RawFlag:X2} — non implémenté (IMG:07A3A)");

        var data = Decompress(payload, header.PayloadSize, out var consumed);
        return new IoFile(data, header, consumed);
    }

    /// <summary>Lit un fichier <c>.IO</c> depuis le disque.</summary>
    public static IoFile Load(string path) => Load(File.ReadAllBytes(path));

    /// <summary>
    /// Décompresse une charge utile. <paramref name="target"/> est la taille attendue,
    /// c'est-à-dire la taille déclarée moins l'en-tête (<c>IMG:07956</c> : <c>sub cx,6</c>).
    /// </summary>
    public static byte[] Decompress(ReadOnlySpan<byte> payload, int target, out int consumed)
    {
        if (payload.Length < WidthTableSize)
            throw new InvalidDataException("charge utile plus courte que la table de largeurs");

        // IMG:07BC2..07BE1 — les 8 premiers octets sont recopiés en cs:0x7CB7 et
        // relus par IMG:07C3D comme 8 largeurs de champ, sélectionnées sur 3 bits.
        // Constantes sur les 96 fichiers (0B 09 0A 0B 07 05 06 07), mais bien lues
        // dans chaque fichier : on ne les code pas en dur.
        var widths = payload[..WidthTableSize].ToArray();

        var bits = new MsbBitReader(payload, WidthTableSize);

        // La dernière correspondance peut déborder la cible de 1 à 4 octets : sa
        // boucle de copie ne s'interrompt pas en cours, le test de fin n'ayant lieu
        // qu'en IMG:07BE6 et IMG:07C30. L'original écrit aussi ce débord dans son
        // tampon ; on prévoit la marge puis on tronque.
        var output = new byte[target + 8];
        var n = 0;

        while (n < target)                                  // IMG:07BE6  call 7CBF
        {
            if (bits.Read(1) != 0)                          // IMG:07BF0  série de littéraux
            {
                // Longueur par groupes de 2 bits cumulés tant que le groupe vaut 3, plus 1.
                var count = 0;
                int chunk;
                do
                {
                    chunk = bits.Read(2);
                    count += chunk;
                } while (chunk == 3);                       // IMG:07C04

                for (var k = 0; k <= count; k++)            // IMG:07C09  inc dx
                    output[n++] = (byte)bits.Read(8);       // IMG:07C25

                // IMG:07C30 — après une série, le code saute directement au
                // traitement d'une correspondance sans relire de bit de sélection.
                if (n >= target)
                    break;
            }

            n = CopyMatch(output, n, widths, ref bits);
        }

        consumed = bits.Position;
        return output[..target];
    }

    /// <summary>Traite une correspondance : sélecteur, déplacement, longueur, recopie.</summary>
    private static int CopyMatch(byte[] output, int n, byte[] widths, ref MsbBitReader bits)
    {
        var sel = bits.Read(3);                             // IMG:07C38  call 7CE9
        var width = widths[sel];                            // IMG:07C3D  cs:[bp+0x7CB7]

        int length, offset;
        if ((sel & 3) != 0)                                 // IMG:07C42 / 07C45
        {
            length = (sel & 3) + 1;                         // IMG:07C47 + 07C4C
            offset = bits.Read(width);
        }
        else                                                // IMG:07C9B
        {
            offset = bits.Read(width);
            var extra = 0;
            int chunk;
            do
            {
                chunk = bits.Read(3);
                extra += chunk;
            } while (chunk == 7);                           // IMG:07CA7

            length = extra + 5;                             // IMG:07CAB add dx,4 puis 07C4C inc dx
        }

        var src = n - offset - 1;                           // IMG:07C8C  ds:[bp+si-1]
        if (src < 0)
            throw new InvalidDataException($"déplacement hors sortie : {offset} en {n}");

        // Recopie octet par octet : les plages peuvent se recouvrir, c'est le
        // mécanisme même des séries répétées. Pas de Buffer.BlockCopy ici.
        for (var k = 0; k < length; k++)
            output[n + k] = output[src + k];

        return n + length;
    }

    /// <summary>
    /// Lecteur de bits du codec <c>.IO</c> : bits pris du poids fort vers le poids
    /// faible, dans des mots de 16 bits <b>gros-boutistes</b> (<c>xchg bl,bh</c>,
    /// <c>IMG:07D14</c>). C'est l'inverse exact du packer de l'EXE.
    /// </summary>
    private ref struct MsbBitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _pos;
        private int _buffer;
        private int _available;

        public MsbBitReader(ReadOnlySpan<byte> data, int start)
        {
            _data = data;
            _pos = start;
            _buffer = 0;
            _available = 0;
        }

        /// <summary>Octets de flux consommés depuis le début de la charge utile.</summary>
        public int Position => _pos;

        private int NextWord()
        {
            // En fin de fichier le décodeur peut précharger un mot incomplet.
            // L'original lit dans un tampon de 8000 octets rechargé (IMG:07D26) et
            // ne s'en soucie pas, le test de fin l'arrêtant avant que le contenu
            // n'importe. On complète par des zéros.
            var hi = _pos < _data.Length ? _data[_pos] : 0;
            var lo = _pos + 1 < _data.Length ? _data[_pos + 1] : 0;
            _pos += 2;
            return (hi << 8) | lo;                          // xchg bl,bh
        }

        /// <summary>Lit <paramref name="count"/> bits, poids fort d'abord.</summary>
        public int Read(int count)
        {
            var value = 0;
            while (count > 0)
            {
                if (_available == 0)
                {
                    _buffer = NextWord();
                    _available = 16;
                }

                var take = Math.Min(count, _available);
                value = (value << take) | ((_buffer >> (_available - take)) & ((1 << take) - 1));
                _available -= take;
                count -= take;
            }

            return value;
        }
    }
}

using System.IO.Compression;

namespace Ishar.Io;

/// <summary>
/// Un encodeur PNG en couleurs indexées — juste ce qu'il faut pour sortir un
/// bloc graphique d'Ishar sans rien perdre.
/// </summary>
/// <remarks>
/// Le format indexé n'est pas une commodité : c'est le format d'origine. Les
/// pixels du jeu SONT des indices de palette, et le DAC les colore au balayage.
/// Un PNG indexé garde donc l'octet exact du blitter dans son <c>IDAT</c> et la
/// palette du script dans son <c>PLTE</c> — changer de palette revient à
/// réécrire 768 octets, comme le fait <c>op_BE</c>. Une conversion en couleurs
/// vraies figerait ce que le jeu laisse mobile.
/// </remarks>
public static class Png
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Écrit une image indexée 8 bits.
    /// </summary>
    /// <param name="chemin">Fichier de destination.</param>
    /// <param name="largeur">Largeur en pixels.</param>
    /// <param name="hauteur">Hauteur en pixels.</param>
    /// <param name="indices">Un octet par pixel, en lignes du haut vers le bas.</param>
    /// <param name="rvb">256 triplets R,V,B sur huit bits.</param>
    /// <param name="zeroTransparent">
    /// Pose l'indice 0 à alpha nul — le zéro du blitter, transparent dans les
    /// formats <c>0x00</c>, <c>0x10</c> et <c>0x14</c>.
    /// </param>
    /// <param name="metadonnees">
    /// Couples clé/valeur écrits en <c>tEXt</c>, entre l'en-tête et les pixels.
    /// C'est ce qui rend le fichier autodescriptif : un PNG renommé ou déplacé
    /// sait encore de quel bloc il vient, quelle base il porte et sous quelle
    /// palette il a été rendu — sans consulter <c>index.json</c>.
    /// </param>
    public static void Ecrire(string chemin, int largeur, int hauteur,
                              ReadOnlySpan<byte> indices, ReadOnlySpan<byte> rvb,
                              bool zeroTransparent,
                              IReadOnlyList<(string Cle, string Valeur)>? metadonnees = null)
    {
        if (indices.Length < largeur * hauteur)
            throw new ArgumentException("moins d'indices que de pixels", nameof(indices));
        if (rvb.Length < 768)
            throw new ArgumentException("palette incomplète", nameof(rvb));

        // Filtre 0 (aucun) en tête de chaque ligne : les images d'Ishar sont
        // petites et le gain d'un filtre adaptatif ne vaut pas son code.
        var brut = new byte[hauteur * (1 + largeur)];
        for (var y = 0; y < hauteur; y++)
            indices.Slice(y * largeur, largeur).CopyTo(brut.AsSpan(y * (1 + largeur) + 1));

        using var flux = new MemoryStream();
        using (var zlib = new ZLibStream(flux, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(brut);

        using var sortie = File.Create(chemin);
        sortie.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        Ecrire32(ihdr, largeur);
        Ecrire32(ihdr[4..], hauteur);
        ihdr[8] = 8;        // huit bits par échantillon
        ihdr[9] = 3;        // couleurs indexées
        ihdr[10] = 0;       // deflate
        ihdr[11] = 0;       // filtrage standard
        ihdr[12] = 0;       // sans entrelacement
        Chunk(sortie, "IHDR", ihdr);
        Chunk(sortie, "PLTE", rvb[..768]);

        if (zeroTransparent)
            Chunk(sortie, "tRNS", [0]);

        if (metadonnees is not null)
            foreach (var (cle, valeur) in metadonnees)
                Chunk(sortie, "tEXt", Texte(cle, valeur));

        Chunk(sortie, "IDAT", flux.GetBuffer().AsSpan(0, (int)flux.Length));
        Chunk(sortie, "IEND", []);
    }

    /// <summary>
    /// Le contenu d'un <c>tEXt</c> : mot-clé, un zéro, puis le texte, le tout en
    /// Latin-1 — ce que la spécification autorise, et rien de plus.
    /// </summary>
    private static byte[] Texte(string cle, string valeur)
    {
        if (cle.Length is 0 or > 79)
            throw new ArgumentException($"mot-clé tEXt de {cle.Length} caractères, hors 1..79", nameof(cle));

        var donnees = new byte[cle.Length + 1 + valeur.Length];
        for (var i = 0; i < cle.Length; i++)
            donnees[i] = Latin1(cle[i], nameof(cle));

        for (var i = 0; i < valeur.Length; i++)
            donnees[cle.Length + 1 + i] = Latin1(valeur[i], nameof(valeur));

        return donnees;
    }

    private static byte Latin1(char c, string quoi) =>
        c is (>= (char)32 and <= (char)126) or (>= (char)161 and <= (char)255)
            ? (byte)c
            : throw new ArgumentException($"caractère U+{(int)c:X4} hors du Latin-1 imprimable", quoi);

    /// <summary>Une image indexée relue depuis un fichier.</summary>
    /// <param name="Indices">Un octet par pixel, en lignes du haut vers le bas — défiltré.</param>
    /// <param name="Plte">256 triplets R,V,B ; complété de zéros si le fichier en porte moins.</param>
    /// <param name="ZeroTransparent">Le <c>tRNS</c> du fichier met l'indice 0 à alpha nul.</param>
    /// <param name="Metadonnees">Les <c>tEXt</c> du fichier, dans l'ordre de lecture.</param>
    public readonly record struct Image(
        int Largeur, int Hauteur, byte[] Indices, byte[] Plte, bool ZeroTransparent,
        IReadOnlyDictionary<string, string> Metadonnees);

    /// <summary>
    /// Relit une image indexée 8 bits — l'inverse exact de <see cref="Ecrire"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ce décodeur sert deux fois : il permet de contrôler que chaque PNG exporté
    /// rend bien l'octet du blitter, et c'est par lui que passeront les assets
    /// redessinés quand le moteur saura les charger. D'où les cinq filtres :
    /// l'export n'écrit que le filtre 0, mais un fichier repassé par un éditeur
    /// reviendra filtré autrement, et le refuser condamnerait le ré-import.
    /// </para>
    /// <para>
    /// Seul le format que le jeu emploie est accepté — huit bits par échantillon,
    /// couleurs indexées, sans entrelacement. Tout le reste est refusé plutôt que
    /// converti : une image en couleurs vraies n'a pas d'indices, elle n'a rien à
    /// faire ici.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidDataException">Le fichier n'est pas un PNG indexé 8 bits intègre.</exception>
    public static Image Lire(string chemin)
    {
        var nom = Path.GetFileName(chemin);
        var d = File.ReadAllBytes(chemin);

        if (d.Length < 8 || !d.AsSpan(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException($"{nom} : signature PNG absente");

        int largeur = 0, hauteur = 0;
        var plte = new byte[768];
        var zeroTransparent = false;
        var metadonnees = new Dictionary<string, string>(StringComparer.Ordinal);
        var entete = false;
        using var idat = new MemoryStream();

        var o = 8;
        while (o + 12 <= d.Length)
        {
            var n = Lire32(d, o);
            if (n < 0 || o + 12 + n > d.Length)
                throw new InvalidDataException($"{nom} : chunk tronqué à l'offset {o}");

            var type = Etiquette(d, o + 4);
            var donnees = d.AsSpan(o + 8, n);

            var crc = Crc(Crc(0xFFFFFFFF, d.AsSpan(o + 4, 4)), donnees) ^ 0xFFFFFFFF;
            if (crc != (uint)Lire32(d, o + 8 + n))
                throw new InvalidDataException($"{nom} : CRC faux sur le chunk {type}");

            switch (type)
            {
                case "IHDR":
                    if (n != 13)
                        throw new InvalidDataException($"{nom} : IHDR de {n} octets");

                    largeur = Lire32(d, o + 8);
                    hauteur = Lire32(d, o + 12);
                    if (largeur <= 0 || hauteur <= 0)
                        throw new InvalidDataException($"{nom} : dimensions {largeur}×{hauteur}");

                    if (donnees[8] != 8 || donnees[9] != 3)
                        throw new InvalidDataException(
                            $"{nom} : {donnees[8]} bits, type de couleur {donnees[9]} — "
                            + "seul l'indexé 8 bits est lu, c'est le format du jeu");

                    if (donnees[10] != 0 || donnees[11] != 0)
                        throw new InvalidDataException($"{nom} : compression ou filtrage non standard");
                    if (donnees[12] != 0)
                        throw new InvalidDataException($"{nom} : entrelacement Adam7 non géré");

                    entete = true;
                    break;

                case "PLTE":
                    donnees[..Math.Min(n, 768)].CopyTo(plte);
                    break;

                // Pour une image indexée, tRNS est un tableau d'alphas parallèle à
                // la palette. Seul l'indice 0 nous intéresse : c'est le zéro du
                // blitter.
                case "tRNS":
                    zeroTransparent = n >= 1 && donnees[0] == 0;
                    break;

                case "tEXt":
                    var zero = donnees.IndexOf((byte)0);
                    if (zero > 0)
                        metadonnees[Latin1(donnees[..zero])] = Latin1(donnees[(zero + 1)..]);

                    break;

                case "IDAT":
                    idat.Write(donnees);
                    break;
            }

            o += 12 + n;
            if (type == "IEND")
                break;
        }

        if (!entete)
            throw new InvalidDataException($"{nom} : pas d'IHDR");
        if (idat.Length == 0)
            throw new InvalidDataException($"{nom} : pas d'IDAT");

        var brut = new byte[hauteur * (1 + largeur)];
        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
            try
            {
                zlib.ReadExactly(brut);
            }
            catch (EndOfStreamException)
            {
                throw new InvalidDataException(
                    $"{nom} : IDAT plus court que les {brut.Length} octets qu'annonce l'IHDR");
            }

        return new Image(largeur, hauteur, Defiltrer(nom, brut, largeur, hauteur),
                         plte, zeroTransparent, metadonnees);
    }

    /// <summary>
    /// Défiltre les lignes — un octet de type de filtre par ligne, puis
    /// <paramref name="largeur"/> octets.
    /// </summary>
    /// <remarks>
    /// Un octet par pixel, donc le voisin de gauche est à <c>x - 1</c> : la
    /// distance des filtres (« bpp ») vaut 1, ce qui simplifie les quatre
    /// prédicteurs. Les octets hors image valent 0, comme le veut la
    /// spécification.
    /// </remarks>
    private static byte[] Defiltrer(string nom, byte[] brut, int largeur, int hauteur)
    {
        var indices = new byte[largeur * hauteur];
        var absente = new byte[largeur];

        for (var y = 0; y < hauteur; y++)
        {
            var filtre = brut[y * (1 + largeur)];
            if (filtre > 4)
                throw new InvalidDataException($"{nom} : filtre {filtre} inconnu à la ligne {y}");

            var ligne = brut.AsSpan(y * (1 + largeur) + 1, largeur);
            var dest = indices.AsSpan(y * largeur, largeur);
            var haut = y > 0 ? indices.AsSpan((y - 1) * largeur, largeur) : absente;

            for (var x = 0; x < largeur; x++)
            {
                int a = x > 0 ? dest[x - 1] : 0;
                int b = haut[x];
                int c = x > 0 ? haut[x - 1] : 0;

                dest[x] = filtre switch
                {
                    0 => ligne[x],
                    1 => (byte)(ligne[x] + a),
                    2 => (byte)(ligne[x] + b),
                    3 => (byte)(ligne[x] + (a + b) / 2),
                    _ => (byte)(ligne[x] + Paeth(a, b, c)),
                };
            }
        }

        return indices;
    }

    /// <summary>Le prédicteur de Paeth — celui des trois voisins dont l'écart à <c>a+b−c</c> est le moindre.</summary>
    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static string Latin1(ReadOnlySpan<byte> d)
    {
        var s = new char[d.Length];
        for (var i = 0; i < d.Length; i++)
            s[i] = (char)d[i];

        return new string(s);
    }

    private static string Etiquette(ReadOnlySpan<byte> d, int o) => Latin1(d.Slice(o, 4));

    private static int Lire32(ReadOnlySpan<byte> d, int o) =>
        (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];

    private static void Chunk(Stream sortie, string type, ReadOnlySpan<byte> donnees)
    {
        Span<byte> longueur = stackalloc byte[4];
        Ecrire32(longueur, donnees.Length);
        sortie.Write(longueur);

        Span<byte> etiquette = stackalloc byte[4];
        for (var i = 0; i < 4; i++)
            etiquette[i] = (byte)type[i];

        sortie.Write(etiquette);
        sortie.Write(donnees);

        var crc = Crc(Crc(0xFFFFFFFF, etiquette), donnees) ^ 0xFFFFFFFF;
        Span<byte> queue = stackalloc byte[4];
        Ecrire32(queue, (int)crc);
        sortie.Write(queue);
    }

    private static void Ecrire32(Span<byte> d, int v)
    {
        d[0] = (byte)(v >> 24);
        d[1] = (byte)(v >> 16);
        d[2] = (byte)(v >> 8);
        d[3] = (byte)v;
    }

    private static readonly uint[] TableCrc = ConstruireTableCrc();

    private static uint[] ConstruireTableCrc()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;

            t[n] = c;
        }

        return t;
    }

    private static uint Crc(uint c, ReadOnlySpan<byte> d)
    {
        foreach (var b in d)
            c = TableCrc[(c ^ b) & 0xFF] ^ (c >> 8);

        return c;
    }
}

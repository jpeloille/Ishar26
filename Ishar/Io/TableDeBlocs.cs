namespace Ishar.Io;

/// <summary>
/// La table de blocs d'une ressource <c>.IO</c> décompressée, lue sans démarrer
/// la machine : ses blocs graphiques et ses palettes.
/// </summary>
/// <remarks>
/// <para>
/// C'est le chemin de <c>IMG:39F5</c>, réduit à ce qu'il faut pour parcourir
/// une ressource à froid. <c>bloc[+0x0E]</c> mène à l'en-tête de table, dont le
/// mot <c>+0</c> donne le déplacement des entrées et le mot <c>+4</c> leur
/// nombre ; chaque entrée fait quatre octets et porte un déplacement 32 bits
/// relatif à elle-même (<c>IMG:45DC</c>).
/// </para>
/// <para>
/// Le nombre d'entrées et le pas des lignes sont vérifiés par
/// <see cref="Verifier"/> : la taille implicite de chaque bloc doit tenir dans
/// l'écart jusqu'au bloc suivant. Sur les 98 ressources d'Ishar 1, 1 616 blocs
/// tombent à l'octet près — c'est ce qui établit le pas <c>(l + 1) / 2</c> des
/// formats 4 bits sur les largeurs impaires, que la prose du §R laissait
/// ambigu.
/// </para>
/// </remarks>
public sealed class TableDeBlocs
{
    private readonly byte[] _data;

    private TableDeBlocs(byte[] data, int table, int entrees, int nombre, IReadOnlyList<Bloc> blocs)
    {
        _data = data;
        Table = table;
        Entrees = entrees;
        Nombre = nombre;
        Blocs = blocs;
    }

    /// <summary>La charge utile décompressée, telle que la VM la tiendrait en mémoire.</summary>
    public ReadOnlySpan<byte> Data => _data;

    /// <summary>Adresse de l'en-tête de table (<c>ressource + [+0x0E]</c>).</summary>
    public int Table { get; }

    /// <summary>Adresse de la première entrée (<c>table + [table]</c>).</summary>
    public int Entrees { get; }

    /// <summary>Nombre d'entrées déclaré (<c>[table+4]</c>).</summary>
    public int Nombre { get; }

    /// <summary>Les blocs résolus, dans l'ordre de la table. Les entrées hors bornes sont écartées.</summary>
    public IReadOnlyList<Bloc> Blocs { get; }

    /// <summary>Une entrée de table résolue.</summary>
    /// <param name="Indice">Son rang dans la table — le numéro que les scripts emploient.</param>
    /// <param name="Adresse">L'adresse du bloc dans la ressource.</param>
    /// <param name="Type">L'octet <c>+0</c> du bloc.</param>
    public readonly record struct Bloc(int Indice, int Adresse, byte Type);

    /// <summary>
    /// Un bloc graphique décodé. <paramref name="Bits"/> vaut 0 pour un
    /// rectangle plein de la couleur <paramref name="Remplissage"/>, 4 ou 8 sinon.
    /// </summary>
    /// <remarks>
    /// Même décodage que <c>Machine.SpriteDuBloc</c> — c'est là qu'est la
    /// référence, avec le détail des sept formats du répartiteur
    /// <c>IMG:EBE5</c>. Les deux garde-fous de la version VM (<c>l &gt; 320</c>,
    /// <c>type 0 en 1×1</c>) ne sont pas repris : ils protègent d'un pointeur
    /// d'enregistrement périmé, situation qui n'existe pas quand on parcourt la
    /// table à froid, et ils écarteraient des blocs légitimes.
    /// </remarks>
    public readonly record struct Dessin(
        int Pixels, int Largeur, int Hauteur, int Bits, byte Base, bool Opaque, byte Remplissage)
    {
        /// <summary>Le pas d'une ligne source, en octets (<c>IMG:ECB0</c>).</summary>
        public int Pas => Bits == 4 ? (Largeur + 1) / 2 : Largeur;
    }

    /// <summary>Lit la table de blocs d'une ressource décompressée.</summary>
    /// <exception cref="InvalidDataException">La ressource est trop courte pour porter une table.</exception>
    public static TableDeBlocs Lire(byte[] data)
    {
        if (data.Length < 0x10)
            throw new InvalidDataException($"ressource de {data.Length} octets, sans en-tête");

        var table = Mot(data, 0x0E);
        if (table + 6 > data.Length)
            throw new InvalidDataException($"table de blocs hors de la ressource ({table:X5})");

        var nombre = Mot(data, table + 4);
        var entrees = table + Mot(data, table);
        var blocs = new List<Bloc>(nombre);

        for (var i = 0; i < nombre; i++)
        {
            var e = entrees + 4 * i;
            if (e + 4 > data.Length)
                continue;

            // IMG:45DC — le déplacement tient sur 32 bits : une ressource de
            // plus de 64 ko (presen.IO en fait 143) place des blocs au-delà de
            // la portée du seul mot bas.
            var bloc = e + Mot(data, e) + Mot(data, e + 2) * 0x10000;
            if (bloc < 0 || bloc + 8 > data.Length)
                continue;

            blocs.Add(new Bloc(i, bloc, data[bloc]));
        }

        return new TableDeBlocs(data, table, entrees, nombre, blocs);
    }

    /// <summary>Vrai si le type porte des pixels ou un remplissage — un bloc exportable.</summary>
    public static bool EstGraphique(byte type) =>
        type is 0x00 or 0x01 or 0x02 or 0x10 or 0x12 or 0x14 or 0x16;

    /// <summary>Décode l'en-tête d'un bloc graphique. <c>null</c> si le type n'en est pas un.</summary>
    public Dessin? DessinDe(int bloc)
    {
        if (bloc < 0 || bloc + 8 > _data.Length)
            return null;

        var type = _data[bloc];
        var l = Mot(_data, bloc + 2) + 1;      // IMG:EC93 — largeur MOINS UN dans le bloc
        var h = Mot(_data, bloc + 4) + 1;

        return type switch
        {
            0x01 => new Dessin(0, l, h, 0, 0, true, _data[bloc + 1]),
            0x00 => new Dessin(bloc + 6, l, h, 4, 0, false, 0),
            0x02 => new Dessin(bloc + 6, l, h, 4, 0, true, 0),
            0x10 => new Dessin(bloc + 8, l, h, 4, _data[bloc + 6], false, 0),
            0x12 => new Dessin(bloc + 8, l, h, 4, _data[bloc + 6], true, 0),
            0x14 => new Dessin(bloc + 8, l, h, 8, 0, false, 0),
            0x16 => new Dessin(bloc + 8, l, h, 8, 0, true, 0),
            _ => null,
        };
    }

    /// <summary>
    /// Rend le bloc en indices de palette, un octet par pixel, l'indice 0
    /// restant celui du blitter — transparent quand le format l'est.
    /// </summary>
    /// <remarks>
    /// Le quartet HAUT vient en premier et l'indice non nul est décalé de la
    /// base du bloc (<c>IMG:EEC3</c>) ; le format 8 bits est un simple octet par
    /// pixel (<c>IMG:EDF2</c>). C'est la boucle de <c>IsharView.DrawSprite</c>,
    /// sans le miroir ni le découpage à l'écran.
    /// </remarks>
    public byte[] Indices(in Dessin d)
    {
        var sortie = new byte[d.Largeur * d.Hauteur];

        if (d.Bits == 0)
        {
            Array.Fill(sortie, d.Remplissage);
            return sortie;
        }

        var pas = d.Pas;
        for (var y = 0; y < d.Hauteur; y++)
        for (var x = 0; x < d.Largeur; x++)
        {
            var o = d.Pixels + y * pas + (d.Bits == 4 ? x / 2 : x);
            if (o >= _data.Length)
                continue;                       // bloc tronqué : le reste demeure à 0

            byte v;
            if (d.Bits == 4)
            {
                var paire = _data[o];
                var q = (x & 1) == 0 ? paire >> 4 : paire & 0x0F;
                v = q == 0 ? (byte)0 : (byte)(q + d.Base);
            }
            else
            {
                v = _data[o];
            }

            sortie[y * d.Largeur + x] = v;
        }

        return sortie;
    }

    /// <summary>
    /// Vrai si le type désigne une pile de couches — <b>bit 7 posé</b>, hors la
    /// sentinelle de palette.
    /// </summary>
    /// <remarks>
    /// Le test n'est pas <c>type == 0xFF</c> : <c>0xFF</c> est la valeur qu'on
    /// observe dans les ressources, pas la condition que le code applique
    /// (<c>Machine.SpawnEntity</c>, <c>IMG:3415</c>). Prendre l'une pour l'autre
    /// écarterait silencieusement une pile d'un autre type.
    /// </remarks>
    public static bool EstPile(byte type) => (type & 0x80) != 0 && type != 0xFE;

    /// <summary>Une couche d'une pile.</summary>
    /// <param name="Bloc">L'indice, dans la MÊME table, du bloc que la couche pose.</param>
    /// <param name="Miroir">Le bit 15 du champ de sous-bloc (<c>IMG:3488</c>), à combiner en XOR.</param>
    public readonly record struct Couche(int Bloc, bool Miroir, short Dx, short Dy, short Dz);

    /// <summary>
    /// Déplie une pile de couches. <c>null</c> si le bloc n'en est pas une.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Le pendant à froid de <c>Machine.SpawnEntity</c> (<c>Vm/Machine.cs:7109-7138</c>),
    /// comme <see cref="DessinDe"/> l'est de <c>Machine.SpriteDuBloc</c> :
    /// <c>[+1]</c> donne le nombre de couches — <b>N, pas N+1</b>, la boucle
    /// <c>IMG:34AD</c> décrémente avant son premier tour — puis viennent N
    /// descripteurs de huit octets.
    /// </para>
    /// <para>
    /// Une pile ne porte aucun pixel : elle agrège d'autres blocs à des
    /// décalages relatifs. C'est pour ça qu'elle échappe à l'export d'images, et
    /// c'est pour ça qu'il faut la sortir autrement — les 1 346 piles des 98
    /// ressources sont la composition des personnages et des décors.
    /// </para>
    /// <para>
    /// Le miroir n'est pas appliqué ici, et Δx n'est pas nié : la VM combine le
    /// bit 15 de la couche au miroir <b>courant</b> de l'entité, qui n'existe pas
    /// quand on lit la table à froid. On rend le descripteur tel qu'il est écrit.
    /// </para>
    /// </remarks>
    public IReadOnlyList<Couche>? CouchesDe(int bloc)
    {
        if (bloc < 0 || bloc + 2 > _data.Length || !EstPile(_data[bloc]))
            return null;

        var nombre = _data[bloc + 1];
        var couches = new List<Couche>(nombre);

        for (var k = 0; k < nombre; k++)
        {
            var q = bloc + 2 + k * 8;
            if (q + 8 > _data.Length)
                break;                              // pile tronquée : on rend ce qui tient

            var sous = Mot(_data, q);
            couches.Add(new Couche(sous & 0x7FFF, (sous & 0x8000) != 0,
                                   (short)Mot(_data, q + 2),
                                   (short)Mot(_data, q + 4),
                                   (short)Mot(_data, q + 6)));
        }

        return couches;
    }

    /// <summary>Vrai si le bloc est une palette (<c>0xFE</c>).</summary>
    public bool EstPalette(int bloc) => bloc + 4 <= _data.Length && _data[bloc] == 0xFE;

    /// <summary>
    /// L'indice où un bloc-palette commence, le nombre de couleurs qu'il
    /// installe, et s'il est au format Atari ST.
    /// </summary>
    public (int Depart, int Nombre, bool St) PorteePalette(int bloc)
    {
        var n = _data[bloc + 1] + 1;            // IMG:5A51 — cl = [+1] ; inc cx
        return (_data[bloc + 2], n == 1 ? 16 : n, n == 1);
    }

    /// <summary>
    /// Installe un bloc-palette dans une table DAC de 768 octets, six bits par
    /// composante — <c>Machine.ApplyPalette</c>, hors machine.
    /// </summary>
    /// <remarks>
    /// Les deux branches comptent. <c>cx == 1</c> n'est pas « une couleur » :
    /// c'est le bloc de SEIZE couleurs au format Atari ST, trois bits par
    /// composante et deux octets chacune, qui commence en <c>[+2]</c>
    /// (<c>IMG:5B1A</c>). L'autre branche lit <c>nombre</c> triplets 8 bits à
    /// <c>[+4]</c>, que le DAC ne prend que sur six (<c>IMG:5A81</c>).
    /// </remarks>
    public void AppliquerPalette(int bloc, byte[] dac)
    {
        var nombre = _data[bloc + 1] + 1;
        var depart = _data[bloc + 2];

        if (nombre == 1)
        {
            for (var i = 0; i < 16 && depart + i < 256; i++)
            {
                var o = bloc + 2 + i * 2;
                if (o + 1 >= _data.Length)
                    break;

                var b0 = _data[o];
                var b1 = _data[o + 1];
                var k = (depart + i) * 3;
                dac[k + 0] = Etendre(b0 << 3);
                dac[k + 1] = Etendre((b1 & 0xF0) >> 1);
                dac[k + 2] = Etendre((b1 & 0x0F) << 3);
            }

            return;
        }

        for (var i = 0; i < nombre && depart + i < 256; i++)
        for (var c = 0; c < 3; c++)
        {
            var o = bloc + PaletteHeader + i * 3 + c;
            if (o < _data.Length)
                dac[(depart + i) * 3 + c] = (byte)(_data[o] >> 2);
        }
    }

    /// <summary>
    /// Contrôle de bornes : la taille implicite de chaque bloc doit tenir dans
    /// l'écart jusqu'au bloc suivant.
    /// </summary>
    /// <remarks>
    /// C'est le garde-fou du format, et le pendant du test d'or du codec : un
    /// pas de ligne faux ou un nombre d'entrées faux produit aussitôt un
    /// chevauchement. Depuis que <see cref="CouchesDe"/> lit les piles, elles
    /// entrent dans le compte comme les autres : <c>2 + 8·N</c> octets. Il ne
    /// reste plus de type sans taille connue.
    /// </remarks>
    /// <returns>Le compte des blocs mesurables, de ceux qui tombent juste, et le détail des débords.</returns>
    public Bilan Verifier()
    {
        var adresses = Blocs.Select(b => b.Adresse).Distinct().Order().ToArray();
        var debords = new List<Debord>();
        int mesurables = 0, exacts = 0, remplissage = 0;

        foreach (var b in Blocs)
        {
            if (TailleConnue(b.Adresse) is not { } t)
                continue;

            mesurables++;
            var rang = Array.BinarySearch(adresses, b.Adresse);
            var suivant = rang + 1 < adresses.Length ? adresses[rang + 1] : _data.Length;
            var ecart = suivant - b.Adresse;

            if (t > ecart)
                debords.Add(new Debord(b, t, ecart));
            else if (t == ecart)
                exacts++;
            else
                remplissage++;
        }

        return new Bilan(Nombre, Blocs.Count, mesurables, exacts, remplissage, debords);
    }

    /// <summary>Un bloc dont la taille implicite ne tient pas dans l'écart jusqu'au suivant.</summary>
    public readonly record struct Debord(Bloc Bloc, int Taille, int Ecart);

    /// <summary>Ce que le contrôle de bornes rend : la couverture, pas seulement les fautes.</summary>
    /// <param name="Declarees">Entrées annoncées par l'en-tête de table.</param>
    /// <param name="Resolues">Entrées dont le déplacement tombe dans la ressource.</param>
    /// <param name="Mesurables">Blocs dont le format donne la taille — pixels, remplissages, palettes.</param>
    /// <param name="Exacts">Ceux dont la taille est exactement l'écart jusqu'au bloc suivant.</param>
    /// <param name="Remplissage">Ceux qui laissent des octets libres derrière eux.</param>
    /// <param name="Debords">Ceux qui mordent sur leur voisin — le format serait en cause.</param>
    public readonly record struct Bilan(
        int Declarees, int Resolues, int Mesurables, int Exacts, int Remplissage,
        IReadOnlyList<Debord> Debords);

    /// <summary>Les indices de palette que les palettes de la ressource installent elles-mêmes.</summary>
    /// <remarks>
    /// La couverture se juge par indice, pas par fichier. Une palette de seize
    /// couleurs à <c>0x40</c> ne couvre que <c>0x40..0x4F</c> : un sprite 4 bits
    /// de base <c>0x41</c> atteint <c>0x50</c>, et DARKWIZ en a un de base
    /// <c>0x62</c>. Ces pixels-là empruntent leur couleur, quoi que la ressource
    /// porte par ailleurs.
    /// </remarks>
    public bool[] CouvertureLocale()
    {
        var couvert = new bool[256];
        foreach (var b in Blocs.Where(b => b.Type == 0xFE))
        {
            var (depart, n, _) = PorteePalette(b.Adresse);
            for (var i = depart; i < depart + n && i < 256; i++)
                couvert[i] = true;
        }

        return couvert;
    }

    /// <summary>La taille d'un bloc quand le format la donne, <c>null</c> sinon.</summary>
    public int? TailleConnue(int bloc)
    {
        if (bloc + 8 > _data.Length)
            return null;

        var type = _data[bloc];
        if (type == 0xFE)
        {
            var (_, n, st) = PorteePalette(bloc);
            return st ? 2 + 32 : 4 + n * 3;
        }

        // Une pile : l'octet de type, le compte, puis huit octets par couche.
        if (EstPile(type))
            return 2 + 8 * _data[bloc + 1];

        return DessinDe(bloc) is { } d
            ? d.Bits == 0 ? 6 : (d.Pixels - bloc) + d.Pas * d.Hauteur
            : null;
    }

    /// <summary><c>IMG:5AC9</c> — un niveau nul le reste, les autres saturent leurs trois bits bas.</summary>
    private static byte Etendre(int v)
    {
        v &= 0xFF;
        return (byte)(v == 0 ? 0 : v | 7);
    }

    private static int Mot(ReadOnlySpan<byte> d, int o) => d[o] | (d[o + 1] << 8);

    /// <summary>En-tête d'un bloc-palette 0xFE avant les triplets RGB.</summary>
    private const int PaletteHeader = 4;
}

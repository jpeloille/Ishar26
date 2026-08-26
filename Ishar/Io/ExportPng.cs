using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ishar.Io;

/// <summary>
/// Sort en PNG tous les blocs graphiques des ressources <c>.IO</c> d'un
/// répertoire, avec la palette que la ressource porte elle-même.
/// </summary>
/// <remarks>
/// <para>
/// L'export ne démarre pas la machine : il décompresse (<see cref="IoArchive"/>,
/// couvert par le test d'or), lit la table de blocs (<see cref="TableDeBlocs"/>)
/// et rend chaque bloc graphique. C'est la couverture complète des pixels du
/// jeu : les blocs <c>0xFF</c> n'en portent aucun — ce sont des piles de
/// couches que le système d'entités consomme (§S.6) — et les <c>0xFE</c> sont
/// des palettes.
/// </para>
/// <para>
/// <b>La palette est la seule part incertaine.</b> Trente et une ressources
/// portent la leur ; les soixante-sept autres n'ont que des sprites 4 bits
/// décalés d'une base (<c>[bloc+6]</c>) et empruntent la palette que le décor a
/// chargée au moment où le jeu les affiche. Les banques 0x60 à 0xD0 —
/// personnages, objets — sont communes à toute la famille de palettes
/// <c>F*.IO</c> et sortent donc justes sous n'importe laquelle ; les banques
/// 0x00 à 0x50 changent avec le décor, et c'est précisément là que vivent les
/// bases de VILLE, PLAINE, FORET et des cavernes. Pour ces blocs-là,
/// <c>--palette</c> n'est pas un ornement : c'est le réglage qui décide de la
/// couleur.
/// </para>
/// </remarks>
public static class ExportPng
{
    /// <summary>
    /// Le nom de fichier d'un bloc, et le dossier de la ressource qui le porte.
    /// </summary>
    /// <remarks>
    /// La convention est ici, en un seul endroit, parce que <see cref="VerifierPng"/>
    /// doit la lire exactement comme l'export l'écrit : deux copies qui dérivent
    /// feraient passer un contrôle vert sur des fichiers introuvables.
    /// </remarks>
    public static string NomDeFichier(int indice, byte type, int largeur, int hauteur) =>
        $"b{indice:D3}_t{type:X2}_{largeur}x{hauteur}.png";

    /// <summary>Le dossier d'une ressource, tiré du nom du <c>.IO</c>.</summary>
    public static string NomDeDossier(string cheminIo) =>
        Path.GetFileNameWithoutExtension(cheminIo).ToUpperInvariant();

    /// <summary>La clé <c>tEXt</c> qui nomme la palette employée — la seule qui varie d'un jeu à l'autre.</summary>
    public const string ClePalette = "Ishar.palette";

    /// <summary>
    /// Ce qu'un PNG dit de lui-même et qui ne dépend pas de la palette : sa
    /// ressource, son bloc, son format.
    /// </summary>
    /// <remarks>
    /// Écrites par l'export, relues par <see cref="VerifierPng"/> qui reconstruit
    /// la même liste et la compare — d'où la méthode partagée plutôt que deux
    /// jeux de littéraux. Ce sont ces champs qui permettront de reconstruire un
    /// quartet depuis un indice (<c>quartet = indice − base</c>) quand le
    /// ré-import viendra, sans dépendre d'<c>index.json</c>.
    /// </remarks>
    public static List<(string Cle, string Valeur)> MetadonneesStables(
        string ressource, int bloc, byte type, in TableDeBlocs.Dessin d, int empruntes) =>
    [
        ("Ishar.ressource", ressource),
        ("Ishar.bloc", bloc.ToString()),
        ("Ishar.type", $"{type:X2}"),
        ("Ishar.bits", d.Bits.ToString()),
        ("Ishar.base", d.Base.ToString()),
        ("Ishar.opaque", d.Opaque ? "oui" : "non"),
        ("Ishar.indices-empruntes", empruntes.ToString()),
    ];

    /// <param name="sourceDir">Répertoire des <c>.IO</c> d'origine (<c>master/Ishar</c>).</param>
    /// <param name="outDir">Répertoire de destination — créé au besoin.</param>
    /// <param name="paletteSource">
    /// Ressource dont les palettes servent de fond commun aux ressources qui
    /// n'en portent pas — <c>FICHIER.IO</c>, ou <c>FICHIER.IO#&lt;bloc&gt;</c>
    /// pour n'en retenir qu'une. Par défaut <c>FVILLE.IO</c> du répertoire source.
    /// </param>
    /// <param name="verbose">Détaille chaque fichier.</param>
    /// <returns>0 si tout est sorti, 1 si une ressource a échoué.</returns>
    public static int Run(string sourceDir, string outDir, string? paletteSource, bool verbose)
    {
        if (!Directory.Exists(sourceDir))
        {
            Console.Error.WriteLine($"répertoire introuvable : {sourceDir}");
            return 2;
        }

        var fichiers = Directory.GetFiles(sourceDir)
            .Where(f => Path.GetExtension(f).Equals(".IO", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        if (fichiers.Length == 0)
        {
            Console.Error.WriteLine($"aucun fichier .IO dans {sourceDir}");
            return 2;
        }

        byte[] fond;
        string nomDuFond;
        try
        {
            (fond, nomDuFond) = PaletteDeFond(sourceDir, paletteSource);
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }

        Directory.CreateDirectory(outDir);

        var rapport = new List<Ressource>();
        int images = 0, echecs = 0, vides = 0, couches = 0, couchesSansImage = 0;
        int composees = 0, ecartees = 0;
        int declarees = 0, resolues = 0, mesurables = 0, exacts = 0, remplissage = 0, debords = 0;

        foreach (var chemin in fichiers)
        {
            var nom = Path.GetFileName(chemin);
            var racine = NomDeDossier(nom);

            TableDeBlocs table;
            try
            {
                table = TableDeBlocs.Lire(IoArchive.Load(chemin).Data);
            }
            catch (Exception e)
            {
                Console.WriteLine($"  {nom,-14} ERREUR   {e.GetType().Name}: {e.Message}");
                echecs++;
                continue;
            }

            var bilan = table.Verifier();
            declarees += bilan.Declarees;
            resolues += bilan.Resolues;
            mesurables += bilan.Mesurables;
            exacts += bilan.Exacts;
            remplissage += bilan.Remplissage;
            debords += bilan.Debords.Count;
            foreach (var (b, taille, ecart) in bilan.Debords)
                Console.WriteLine($"  {nom,-14} DEBORD   bloc {b.Indice} ({b.Type:X2}) "
                                  + $"à {b.Adresse:X5} : {taille} o pour {ecart} disponibles");

            var palettes = table.Blocs.Where(b => b.Type == 0xFE).ToArray();
            var graphiques = table.Blocs.Where(b => TableDeBlocs.EstGraphique(b.Type)).ToArray();

            // Le fond, puis les palettes de la ressource dans l'ordre de la
            // table : c'est l'état où le script laisse le DAC quand il les a
            // toutes posées.
            var complete = (byte[])fond.Clone();
            foreach (var p in palettes)
                table.AppliquerPalette(p.Adresse, complete);

            // Plusieurs palettes veulent dire plusieurs écrans dans la même
            // ressource — PRESEN en a six, GEREN dix-neuf. On sort alors un jeu
            // par palette, chacun complet : le fond, toutes les palettes, puis
            // celle-là par-dessus. Rien n'est laissé au choix implicite.
            var variantes = new List<(string Dossier, byte[] Dac)>();
            if (palettes.Length > 1)
                foreach (var p in palettes)
                {
                    var dac = (byte[])complete.Clone();
                    table.AppliquerPalette(p.Adresse, dac);
                    variantes.Add(($"pal{p.Indice:D2}", dac));
                }
            else
                variantes.Add(("", complete));

            // La couverture se compte par INDICE et sur les pixels réellement
            // posés, pas par fichier : une palette de seize couleurs à 0x40 ne
            // dit rien du sprite voisin de base 0x62.
            var couvert = table.CouvertureLocale();
            var dessins = new List<(TableDeBlocs.Dessin Dessin, Image Fiche)>();
            foreach (var b in graphiques)
            {
                if (table.DessinDe(b.Adresse) is not { } d)
                    continue;

                var employes = new bool[256];
                foreach (var v in table.Indices(d))
                    if (v != 0 || d.Opaque)
                        employes[v] = true;

                var utilises = employes.Count(x => x);
                var empruntes = Enumerable.Range(0, 256).Count(i => employes[i] && !couvert[i]);

                dessins.Add((d, new Image(b.Indice, $"{b.Type:X2}", d.Largeur, d.Hauteur,
                                          d.Bits, d.Base, d.Opaque,
                                          utilises, empruntes,
                                          NomDeFichier(b.Indice, b.Type, d.Largeur, d.Hauteur))));
            }

            // Les piles ne portent pas de pixels : elles disent comment les
            // autres blocs s'empilent. Sans elles, l'export montre les morceaux
            // d'un personnage sans dire comment il est assemblé.
            var parBloc = dessins.ToDictionary(x => x.Fiche.Bloc, x => x.Fiche.Fichier);
            var adresseDe = table.Blocs.GroupBy(b => b.Indice)
                                 .ToDictionary(g => g.Key, g => g.First().Adresse);

            var piles = new List<Pile>();
            var planches = new List<(int Bloc, Planche P, string Fichier)>();

            foreach (var b in table.Blocs.Where(b => TableDeBlocs.EstPile(b.Type)))
            {
                var cs = table.CouchesDe(b.Adresse) ?? [];
                var planche = Composer(table, adresseDe, cs);
                var fichier = planche.Pixels is null ? null : $"p{b.Indice:D3}.png";

                if (planche.Pixels is not null)
                    planches.Add((b.Indice, planche, fichier!));

                piles.Add(new Pile(
                    b.Indice, $"{b.Type:X2}",
                    cs.Select(c => new CoucheFiche(c.Bloc, c.Miroir, c.Dx, c.Dy, c.Dz,
                                                   parBloc.GetValueOrDefault(c.Bloc))).ToArray(),
                    fichier is null ? null : $"piles/{fichier}",
                    planche.Motif));
            }

            composees += planches.Count;
            ecartees += piles.Count - planches.Count;
            couches += piles.Sum(p => p.Couches.Length);
            couchesSansImage += piles.Sum(p => p.Couches.Count(c => c.Fichier is null));

            if (dessins.Count == 0)
                vides++;
            else
                foreach (var (dossier, dac) in variantes)
                {
                    var cible = Path.Combine(outDir, racine, dossier);
                    Directory.CreateDirectory(cible);

                    var rvb = VersRvb(dac);

                    // Le nom de la palette dit ce que le fichier montre : le fond
                    // employé, et le jeu quand la ressource en porte plusieurs.
                    var palette = dossier.Length == 0 ? nomDuFond : $"{nomDuFond}+{dossier}";

                    foreach (var (d, fiche) in dessins)
                    {
                        var meta = MetadonneesStables(nom, fiche.Bloc, Convert.ToByte(fiche.Type, 16),
                                                      d, fiche.IndicesEmpruntes);
                        meta.Add((ClePalette, palette));

                        Png.Ecrire(Path.Combine(cible, fiche.Fichier), d.Largeur, d.Hauteur,
                                   table.Indices(d), rvb, !d.Opaque, meta);
                        images++;
                    }

                    if (planches.Count == 0)
                        continue;

                    // Les planches sont des aperçus d'assemblage, pas des blocs :
                    // elles vivent à part pour qu'aucun contrôle ne les prenne
                    // pour des images de la table.
                    var dossierPiles = Path.Combine(cible, "piles");
                    Directory.CreateDirectory(dossierPiles);

                    foreach (var (bloc, p, fichier) in planches)
                        Png.Ecrire(Path.Combine(dossierPiles, fichier), p.Largeur, p.Hauteur,
                                   p.Pixels!, rvb, p.ZeroTransparent,
                                   [("Ishar.ressource", nom), ("Ishar.pile", bloc.ToString()),
                                    (ClePalette, palette)]);
                }

            rapport.Add(new Ressource(
                nom,
                table.Nombre,
                table.Blocs.Count,
                graphiques.Length,
                table.Blocs.Count(b => TableDeBlocs.EstPile(b.Type)),
                piles.ToArray(),
                palettes.Select(p =>
                {
                    var (depart, n, st) = table.PorteePalette(p.Adresse);
                    return new Palette(p.Indice, depart, n, st ? "ST 3 bits" : "VGA 6 bits");
                }).ToArray(),
                dessins.Count == 0 ? "sans objet"
                : dessins.All(x => x.Fiche.IndicesEmpruntes == 0) ? "propre"
                : dessins.All(x => x.Fiche.IndicesEmpruntes == x.Fiche.IndicesUtilises) ? $"empruntée à {nomDuFond}"
                : $"partielle — {dessins.Count(x => x.Fiche.IndicesEmpruntes > 0)} blocs sur "
                  + $"{dessins.Count} empruntent au moins un indice à {nomDuFond}",
                variantes.Select(v => v.Dossier).ToArray(),
                dessins.Select(x => x.Fiche).ToArray()));

            if (verbose)
                Console.WriteLine($"  {racine,-14} {graphiques.Length,4} images, "
                                  + $"{palettes.Length} palette(s), "
                                  + $"{table.Blocs.Count(b => b.Type == 0xFF),4} multi-couches"
                                  + (variantes.Count > 1 ? $"  → {variantes.Count} jeux" : ""));
        }

        var index = Path.Combine(outDir, "index.json");
        File.WriteAllText(index, JsonSerializer.Serialize(
            new Index(nomDuFond, rapport.ToArray()),
            new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never }));

        Console.WriteLine();
        Console.WriteLine($"{images} PNG écrits depuis {fichiers.Length - echecs} ressources, "
                          + $"dans {Path.GetFullPath(outDir)}");
        Console.WriteLine($"format : {declarees} entrées déclarées, {resolues} résolues ; "
                          + $"{mesurables} blocs mesurables, {exacts} à l'octet près, "
                          + $"{remplissage} suivis de remplissage, {debords} en débord");
        Console.WriteLine($"piles de couches : {rapport.Sum(r => r.Piles.Length)} piles, {couches} couches — "
                          + "elles ne portent pas de pixels, elles disent l'assemblage ; "
                          + $"{couchesSansImage} renvoient à un bloc sans image");
        Console.WriteLine($"planches d'assemblage : {composees} composées, {ecartees} écartées — "
                          + "motif par pile dans index.json ; les composer toutes demande "
                          + "l'ordre de tracé, donc la machine");
        Console.WriteLine($"palette de fond : {nomDuFond} — elle colore les {rapport.Count(r => r.Palettes.Length == 0)} "
                          + "ressources qui n'en portent pas ; "
                          + $"{rapport.Sum(r => r.Blocs.Count(b => b.IndicesEmpruntes > 0))} blocs sur "
                          + $"{rapport.Sum(r => r.Blocs.Length)} lui empruntent au moins un indice");
        if (vides > 0)
            Console.WriteLine($"{vides} ressources sans bloc graphique : "
                              + string.Join(", ", rapport.Where(r => r.Images == 0).Select(r => r.Fichier)));
        if (echecs > 0)
            Console.WriteLine($"{echecs} ressources en erreur");

        Console.WriteLine($"détail par bloc : {index}");
        return echecs == 0 ? 0 : 1;
    }

    /// <summary>Une planche composite prête à écrire, et le motif d'un refus.</summary>
    private readonly record struct Planche(
        byte[]? Pixels, int Largeur, int Hauteur, bool ZeroTransparent, string? Motif);

    /// <summary>
    /// Assemble une pile de couches en une seule image — quand c'est exact, et
    /// seulement quand ça l'est.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La position d'écran d'une couche est <c>y' = k·Δy − Δz</c>
    /// (<c>Vm/Machine.cs:7520-7534</c>). Le <c>k</c> est l'échelle de l'élément,
    /// qui n'existe pas quand on lit la table à froid. <b>Δy constant</b> le fait
    /// disparaître : il ne reste que <c>−Δz</c>, exact. Δy variable, non — et
    /// c'est le cas de 440 piles sur 1 346, qu'il vaut mieux ne pas composer que
    /// composer de travers.
    /// </para>
    /// <para>
    /// À profondeur égale, l'ordre de tracé retombe sur des clés que la pile ne
    /// porte pas : la VM départage par <c>+0x20</c> puis par priorité, égales
    /// entre couches d'une même pose. On ne compose donc que les piles dont les
    /// couches <b>ne se chevauchent pas</b>, où l'ordre est indifférent — ou qui
    /// n'ont qu'une couche.
    /// </para>
    /// <para>
    /// Les piles écartées sont nommées dans <c>index.json</c> avec leur motif.
    /// Composer les autres demande l'ordre réel, donc la machine.
    /// </para>
    /// </remarks>
    private static Planche Composer(TableDeBlocs table,
                                    IReadOnlyDictionary<int, int> adresseDe,
                                    IReadOnlyList<TableDeBlocs.Couche> couches)
    {
        if (couches.Count == 0)
            return new Planche(null, 0, 0, false, "pile vide");

        var pieces = new List<(TableDeBlocs.Couche C, TableDeBlocs.Dessin D, int X, int Y)>(couches.Count);
        foreach (var c in couches)
        {
            if (!adresseDe.TryGetValue(c.Bloc, out var adresse) || table.DessinDe(adresse) is not { } d)
                return new Planche(null, 0, 0, false, $"la couche renvoie au bloc {c.Bloc}, sans image");

            // Le blitter centre le sprite sur le point projeté (IMG:390F).
            // `k·Δy` est un décalage commun quand Δy est constant : il tombe.
            pieces.Add((c, d, c.Dx - (d.Largeur - 1) / 2, -c.Dz - (d.Hauteur - 1) / 2));
        }

        if (pieces.Count > 1)
        {
            if (pieces.Select(p => p.C.Dy).Distinct().Count() > 1)
                return new Planche(null, 0, 0, false,
                                   "Δy variable — la profondeur dépend de l'échelle de l'élément, "
                                   + "que la table ne porte pas");

            for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
                if (pieces[i].X < pieces[j].X + pieces[j].D.Largeur
                    && pieces[j].X < pieces[i].X + pieces[i].D.Largeur
                    && pieces[i].Y < pieces[j].Y + pieces[j].D.Hauteur
                    && pieces[j].Y < pieces[i].Y + pieces[i].D.Hauteur)
                    return new Planche(null, 0, 0, false,
                                       "couches chevauchantes à profondeur égale — "
                                       + "l'ordre de tracé vient de la machine");

            // Un fond d'indice 0 sous une couche opaque serait une couleur, pas
            // du vide : on ne mêle pas les deux dans une planche.
            if (pieces.Any(p => p.D.Opaque) && pieces.Any(p => !p.D.Opaque))
                return new Planche(null, 0, 0, false,
                                   "opacités mêlées — le fond de la planche ne serait pas du vide");
        }

        var x0 = pieces.Min(p => p.X);
        var y0 = pieces.Min(p => p.Y);
        var largeur = pieces.Max(p => p.X + p.D.Largeur) - x0;
        var hauteur = pieces.Max(p => p.Y + p.D.Hauteur) - y0;

        var canevas = new byte[largeur * hauteur];
        foreach (var (c, d, px, py) in pieces)
        {
            var source = table.Indices(d);
            for (var y = 0; y < d.Hauteur; y++)
            for (var x = 0; x < d.Largeur; x++)
            {
                // Le miroir de la couche est son bit 15 (IMG:3488) ; l'entité
                // est prise au repos, donc le XOR se réduit à ce bit.
                var v = source[y * d.Largeur + (c.Miroir ? d.Largeur - 1 - x : x)];
                if (v != 0 || d.Opaque)
                    canevas[(py - y0 + y) * largeur + px - x0 + x] = v;
            }
        }

        return new Planche(canevas, largeur, hauteur, !pieces[0].D.Opaque, null);
    }

    /// <summary>
    /// La palette qui sert de fond aux ressources sans palette propre.
    /// </summary>
    /// <remarks>
    /// Par défaut <c>FVILLE.IO</c> : c'est un fond de décor à 256 couleurs, et
    /// sa moitié haute — les banques 0x60 à 0xD0, personnages et objets — est
    /// identique à celle de FCAVE, FTEMPLE, FOND, FRISE, GEREN et GERDEP. Les
    /// blocs qui l'empruntent y trouvent donc leurs vraies couleurs partout
    /// sauf dans les banques de décor.
    /// </remarks>
    private static (byte[] Dac, string Nom) PaletteDeFond(string sourceDir, string? demande)
    {
        // FICHIER.IO#<bloc> désigne UNE palette de la ressource. Sans le
        // suffixe, elles sont toutes posées dans l'ordre de la table — la
        // dernière l'emporte, ce qui ne convient pas quand la ressource en
        // porte plusieurs pour plusieurs écrans : PRESEN a quatre rampes ST à
        // l'indice 0, et c'est l'une d'elles que veut un sprite 4 bits de base
        // 0 comme le titre de PRESTI.
        int? bloc = null;
        var chemin = demande;
        if (chemin is not null && chemin.LastIndexOf('#') is var d and >= 0)
        {
            if (!int.TryParse(chemin[(d + 1)..], out var n))
                throw new ArgumentException($"--palette : « {chemin[(d + 1)..]} » n'est pas un numéro de bloc");

            bloc = n;
            chemin = chemin[..d];
        }

        chemin ??= Directory.GetFiles(sourceDir)
            .FirstOrDefault(f => Path.GetFileName(f).Equals("FVILLE.IO", StringComparison.OrdinalIgnoreCase));

        var dac = new byte[768];

        if (chemin is null || !File.Exists(chemin))
        {
            // Sans palette de fond, une rampe de gris : les indices restent
            // lisibles et rien ne se fait passer pour une couleur d'origine.
            for (var i = 0; i < 256; i++)
                dac[i * 3] = dac[i * 3 + 1] = dac[i * 3 + 2] = (byte)(i >> 2);

            return (dac, "rampe de gris (aucune ressource de palette)");
        }

        var table = TableDeBlocs.Lire(IoArchive.Load(chemin).Data);
        var palettes = table.Blocs.Where(b => b.Type == 0xFE).ToArray();

        if (bloc is { } indice)
        {
            var choisi = palettes.FirstOrDefault(b => b.Indice == indice, new TableDeBlocs.Bloc(-1, 0, 0));
            if (choisi.Indice < 0)
                throw new ArgumentException(
                    $"--palette : le bloc {indice} de {Path.GetFileName(chemin)} n'est pas une palette. "
                    + $"Palettes disponibles : {string.Join(", ", palettes.Select(b => b.Indice))}");

            table.AppliquerPalette(choisi.Adresse, dac);
            return (dac, $"{Path.GetFileName(chemin)}#{indice}");
        }

        foreach (var b in palettes)
            table.AppliquerPalette(b.Adresse, dac);

        return (dac, Path.GetFileName(chemin));
    }

    /// <summary>
    /// Six bits par composante — ce que le DAC reçoit — ramenés à huit, comme
    /// le fait la fenêtre (<c>IsharView.Colors</c>).
    /// </summary>
    private static byte[] VersRvb(byte[] dac)
    {
        var rvb = new byte[768];
        for (var i = 0; i < 768; i++)
            rvb[i] = (byte)Math.Min(255, dac[i] * 255 / 63);

        return rvb;
    }

    private sealed record Index(string PaletteDeFond, Ressource[] Ressources);

    private sealed record Ressource(
        string Fichier, int EntreesDeclarees, int BlocsResolus, int Images, int MultiCouches,
        Pile[] Piles, Palette[] Palettes, string Coloration, string[] Jeux, Image[] Blocs);

    /// <summary>Une pile de couches — un bloc qui en agrège d'autres, sans porter de pixels.</summary>
    /// <param name="Planche">L'aperçu d'assemblage, ou <c>null</c> s'il n'est pas exact.</param>
    /// <param name="Motif">Pourquoi la planche manque — jamais tu, jamais deviné.</param>
    private sealed record Pile(int Bloc, string Type, CoucheFiche[] Couches,
                               string? Planche, string? Motif);

    /// <param name="Fichier">
    /// Le PNG du sous-bloc, ou <c>null</c> quand la couche renvoie à une autre
    /// pile ou à un bloc sans image — cas à ne pas taire, il change la lecture.
    /// </param>
    private sealed record CoucheFiche(
        int Bloc, bool Miroir, short Dx, short Dy, short Dz, string? Fichier);

    private sealed record Palette(int Bloc, int Depart, int Nombre, string Format);

    /// <param name="IndicesUtilises">Indices de palette réellement posés par ce bloc.</param>
    /// <param name="IndicesEmpruntes">
    /// Ceux d'entre eux qu'aucune palette de la ressource n'installe : leur
    /// couleur vient de la palette de fond, elle n'est pas dans le fichier.
    /// </param>
    private sealed record Image(
        int Bloc, string Type, int Largeur, int Hauteur, int Bits, byte Base, bool Opaque,
        int IndicesUtilises, int IndicesEmpruntes, string Fichier);
}

namespace Ishar.Io;

/// <summary>
/// Test d'or de l'export PNG : relit chaque image sortie et vérifie qu'elle rend
/// l'octet exact du bloc dont elle vient.
/// </summary>
/// <remarks>
/// <para>
/// C'est le pendant de <see cref="IoGoldenCheck"/> pour l'étage au-dessus. Le
/// test d'or du codec établit que la décompression est juste ; celui-ci établit
/// que ce qu'on en tire — les pixels — l'est aussi, et qu'aucun bloc n'a été
/// oublié en chemin. Sans lui, « le PNG est à l'identique du <c>.IO</c> » reste
/// une intention.
/// </para>
/// <para>
/// La comparaison porte sur les <b>indices</b>, pas sur les couleurs : le
/// <c>PLTE</c> est un choix de rendu (voir <see cref="ExportPng"/>), l'<c>IDAT</c>
/// est la donnée. Un jeu de palettes multiples doit donc rendre exactement les
/// mêmes indices dans chaque <c>pal&lt;NN&gt;/</c> ; c'est vérifié de fait,
/// puisque chaque fichier est comparé au même bloc.
/// </para>
/// <para>
/// Le contrôle est aussi celui qui recevra les assets redessinés : mêmes noms,
/// mêmes indices, dimensions multipliées par le facteur d'échelle. D'où le
/// paramètre <paramref name="facteur"/> — à 1, il contrôle l'export d'origine.
/// </para>
/// </remarks>
public static class VerifierPng
{
    /// <param name="pngDir">Répertoire produit par <c>--export-png</c>.</param>
    /// <param name="sourceDir">Répertoire des <c>.IO</c> d'origine (<c>master/Ishar</c>).</param>
    /// <param name="facteur">Échelle attendue des images — 1 pour l'export d'origine.</param>
    /// <param name="verbose">Détaille chaque ressource au lieu du seul résumé.</param>
    /// <returns>0 si tout est conforme, 1 sinon, 2 si un répertoire manque.</returns>
    public static int Run(string pngDir, string sourceDir, int facteur, bool verbose)
    {
        if (!Directory.Exists(pngDir))
        {
            Console.Error.WriteLine($"répertoire introuvable : {pngDir}");
            return 2;
        }

        if (!Directory.Exists(sourceDir))
        {
            Console.Error.WriteLine($"répertoire introuvable : {sourceDir}");
            return 2;
        }

        if (facteur < 1)
        {
            Console.Error.WriteLine($"--facteur {facteur} : le facteur d'échelle vaut au moins 1");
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

        int conformes = 0, ecarts = 0, manquants = 0, sansMeta = 0, ressourcesEnErreur = 0, planches = 0;
        var orphelins = new List<string>();

        foreach (var chemin in fichiers)
        {
            var nom = Path.GetFileName(chemin);
            var racine = ExportPng.NomDeDossier(nom);
            var dossier = Path.Combine(pngDir, racine);

            TableDeBlocs table;
            try
            {
                table = TableDeBlocs.Lire(IoArchive.Load(chemin).Data);
            }
            catch (Exception e)
            {
                Console.WriteLine($"  {nom,-14} ERREUR   {e.GetType().Name}: {e.Message}");
                ressourcesEnErreur++;
                continue;
            }

            // Les indices empruntés se recomptent ici plutôt que de se relire :
            // c'est aussi une donnée à contrôler, pas seulement à transcrire.
            var couvert = table.CouvertureLocale();

            var attendus = new Dictionary<string, (TableDeBlocs.Bloc Bloc, TableDeBlocs.Dessin Dessin, int Empruntes)>(
                StringComparer.Ordinal);

            foreach (var b in table.Blocs.Where(b => TableDeBlocs.EstGraphique(b.Type)))
            {
                if (table.DessinDe(b.Adresse) is not { } d)
                    continue;

                var employes = new bool[256];
                foreach (var v in table.Indices(d))
                    if (v != 0 || d.Opaque)
                        employes[v] = true;

                var empruntes = Enumerable.Range(0, 256).Count(i => employes[i] && !couvert[i]);
                attendus[ExportPng.NomDeFichier(b.Indice, b.Type, d.Largeur, d.Hauteur)] = (b, d, empruntes);
            }

            if (attendus.Count == 0)
            {
                if (verbose)
                    Console.WriteLine($"  {racine,-14} sans bloc graphique");

                continue;
            }

            if (!Directory.Exists(dossier))
            {
                Console.WriteLine($"  {racine,-14} MANQUANT dossier absent, {attendus.Count} blocs non sortis");
                manquants += attendus.Count;
                continue;
            }

            // Racine du dossier plus un niveau : les jeux `pal<NN>/` des
            // ressources à plusieurs palettes. Les `piles/` sont mises de côté :
            // ce sont des aperçus d'assemblage, pas des blocs de la table — les
            // compter comme orphelins reviendrait à reprocher à l'export ce
            // qu'on lui a demandé.
            var tous = Directory.GetFiles(dossier, "*.png", SearchOption.AllDirectories)
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToArray();

            var trouves = tous.Where(f => !EstPlanche(dossier, f)).ToArray();
            planches += tous.Length - trouves.Length;

            var vus = new HashSet<string>(StringComparer.Ordinal);
            int okIci = 0, ecartsIci = 0;

            foreach (var fichier in trouves)
            {
                var court = Path.GetFileName(fichier);
                if (!attendus.TryGetValue(court, out var attendu))
                {
                    orphelins.Add(Path.GetRelativePath(pngDir, fichier));
                    continue;
                }

                vus.Add(court);
                var (bloc, d, empruntes) = attendu;

                Png.Image image;
                try
                {
                    image = Png.Lire(fichier);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"  {racine,-14} ECART    {court} : {e.Message}");
                    ecartsIci++;
                    continue;
                }

                var problemes = Comparer(image, d, table, facteur);

                var stables = ExportPng.MetadonneesStables(nom, bloc.Indice, bloc.Type, d, empruntes);
                if (image.Metadonnees.Count == 0)
                    sansMeta++;
                else
                    foreach (var (cle, valeur) in stables)
                        if (!image.Metadonnees.TryGetValue(cle, out var lu))
                            problemes.Add($"{cle} absent");
                        else if (lu != valeur)
                            problemes.Add($"{cle} = « {lu} », attendu « {valeur} »");

                if (problemes.Count == 0)
                {
                    okIci++;
                }
                else
                {
                    ecartsIci++;
                    Console.WriteLine($"  {racine,-14} ECART    {court} : {string.Join(" ; ", problemes)}");
                }
            }

            var absents = attendus.Keys.Where(k => !vus.Contains(k)).Order(StringComparer.Ordinal).ToArray();
            foreach (var k in absents)
                Console.WriteLine($"  {racine,-14} MANQUANT {k}");

            conformes += okIci;
            ecarts += ecartsIci;
            manquants += absents.Length;

            if (verbose)
                Console.WriteLine($"  {racine,-14} {okIci,4} conformes, {ecartsIci} en écart, "
                                  + $"{absents.Length} manquants, sur {attendus.Count} blocs");
        }

        foreach (var o in orphelins)
            Console.WriteLine($"  {"",14} ORPHELIN {o}");

        Console.WriteLine();
        Console.WriteLine($"{conformes} conformes, {ecarts} en écart, {manquants} manquants, "
                          + $"{orphelins.Count} orphelins, sur {fichiers.Length - ressourcesEnErreur} ressources");
        if (facteur != 1)
            Console.WriteLine($"facteur d'échelle contrôlé : ×{facteur}");
        if (planches > 0)
            Console.WriteLine($"{planches} planches d'assemblage laissées de côté — elles composent des "
                              + "blocs, elles n'en sont pas ; leur exactitude se juge dans index.json");
        if (sansMeta > 0)
            Console.WriteLine($"{sansMeta} images sans métadonnées tEXt — export antérieur à leur ajout, "
                              + "les pixels sont vérifiés mais pas leur provenance");
        if (ressourcesEnErreur > 0)
            Console.WriteLine($"{ressourcesEnErreur} ressources en erreur");

        return ecarts == 0 && manquants == 0 && ressourcesEnErreur == 0 ? 0 : 1;
    }

    /// <summary>Vrai si le fichier est un aperçu d'assemblage et non un bloc de la table.</summary>
    private static bool EstPlanche(string dossier, string fichier) =>
        Path.GetRelativePath(dossier, fichier)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Contains("piles", StringComparer.Ordinal);

    /// <summary>
    /// Ce qui doit tenir entre l'image relue et le bloc : les dimensions à
    /// l'échelle, la transparence du format, et les indices eux-mêmes.
    /// </summary>
    /// <remarks>
    /// À <c>facteur == 1</c> la comparaison des indices est directe. Au-delà,
    /// chaque pixel du bloc doit correspondre à un carré de <c>facteur²</c>
    /// pixels de mêmes indices seulement si l'image est un agrandissement pur —
    /// ce qu'un asset redessiné n'est justement pas. On ne contrôle donc que les
    /// dimensions et l'appartenance des indices aux valeurs que le bloc emploie,
    /// ce qui suffit à garantir que la palette reste celle du jeu.
    /// </remarks>
    private static List<string> Comparer(in Png.Image image, in TableDeBlocs.Dessin d,
                                         TableDeBlocs table, int facteur)
    {
        var problemes = new List<string>();

        if (image.Largeur != d.Largeur * facteur || image.Hauteur != d.Hauteur * facteur)
            problemes.Add($"{image.Largeur}×{image.Hauteur}, attendu "
                          + $"{d.Largeur * facteur}×{d.Hauteur * facteur}");

        if (image.ZeroTransparent != !d.Opaque)
            problemes.Add(d.Opaque
                              ? "tRNS présent sur un format opaque"
                              : "tRNS absent sur un format transparent");

        var indices = table.Indices(d);

        if (facteur == 1)
        {
            if (problemes.Count == 0 && !image.Indices.AsSpan().SequenceEqual(indices))
            {
                var n = image.Indices.Zip(indices).Count(p => p.First != p.Second);
                problemes.Add($"{n} pixels sur {indices.Length} diffèrent du bloc");
            }

            return problemes;
        }

        var permis = new bool[256];
        foreach (var v in indices)
            permis[v] = true;

        var hors = image.Indices.Where(v => !permis[v]).Distinct().Order().ToArray();
        if (hors.Length > 0)
            problemes.Add($"indices hors du bloc d'origine : "
                          + string.Join(", ", hors.Take(8).Select(v => $"0x{v:X2}"))
                          + (hors.Length > 8 ? $" (+{hors.Length - 8})" : ""));

        return problemes;
    }
}

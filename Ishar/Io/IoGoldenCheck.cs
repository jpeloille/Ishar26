namespace Ishar.Io;

/// <summary>
/// Test d'or du codec <c>.IO</c> : décompresse tous les fichiers d'un répertoire et
/// compare octet à octet avec une sortie de référence.
/// </summary>
/// <remarks>
/// La référence est produite par <c>master/re/unpack_io.py</c>, elle-même vérifiée
/// reproductible (98 fichiers sur 98, sorties identiques d'une exécution à l'autre).
/// Comparer à cette référence valide le portage sans rien supposer.
/// </remarks>
public static class IoGoldenCheck
{
    /// <param name="sourceDir">Répertoire des <c>.IO</c> d'origine (<c>master/Ishar</c>).</param>
    /// <param name="referenceDir">Sorties de référence (<c>master/re/out/io</c>), ou <c>null</c> pour ne vérifier que la cohérence interne.</param>
    /// <param name="verbose">Détaille chaque fichier au lieu du seul résumé.</param>
    /// <returns>0 si tout est conforme, 1 sinon.</returns>
    public static int Run(string sourceDir, string? referenceDir, bool verbose)
    {
        if (!Directory.Exists(sourceDir))
        {
            Console.Error.WriteLine($"répertoire introuvable : {sourceDir}");
            return 2;
        }

        var files = Directory.GetFiles(sourceDir, "*.IO").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        if (files.Length == 0)
        {
            Console.Error.WriteLine($"aucun fichier .IO dans {sourceDir}");
            return 2;
        }

        int ok = 0, mismatched = 0, failed = 0;

        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            byte[] raw;
            IoArchive.IoFile result;

            try
            {
                raw = File.ReadAllBytes(path);
                result = IoArchive.Load(raw);
            }
            catch (Exception e)
            {
                Console.WriteLine($"  {name,-14} ERREUR   {e.GetType().Name}: {e.Message}");
                failed++;
                continue;
            }

            var header = result.Header;
            var expected = header.PayloadSize;

            // Le flux d'entrée doit être intégralement consommé. On tolère les
            // quelques octets du dernier mot de 16 bits, préchargé mais inutilisé.
            var leftover = header.IsCompressed
                ? raw.Length - header.HeaderSize - result.BytesConsumed
                : 0;

            var problems = new List<string>();
            if (result.Data.Length != expected)
                problems.Add($"taille produite {result.Data.Length}, attendue {expected}");
            if (Math.Abs(leftover) > 8)
                problems.Add($"reste de flux {leftover}");

            if (referenceDir is not null)
            {
                var refPath = Path.Combine(referenceDir, name);
                if (!File.Exists(refPath))
                    problems.Add("pas de référence");
                else if (!File.ReadAllBytes(refPath).AsSpan().SequenceEqual(result.Data))
                    problems.Add("contenu différent de la référence");
            }

            if (problems.Count == 0)
            {
                ok++;
                if (verbose)
                {
                    Console.WriteLine($"  {name,-14} ok  {result.Data.Length,7} o  "
                                      + $"var={header.Variant}  reste={leftover}");

                    // Seul le script principal porte les 16 octets supplémentaires
                    // décrivant l'image mémoire de la VM (IMG:076CF).
                    if (header.IsMainScript)
                        foreach (var line in MainImage.From(raw).Describe().Split(Environment.NewLine))
                            Console.WriteLine($"  {"",14}     {line}");
                }
            }
            else
            {
                mismatched++;
                Console.WriteLine($"  {name,-14} ECART    {string.Join(" ; ", problems)}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{ok} conformes, {mismatched} en écart, {failed} en erreur, sur {files.Length}");
        if (referenceDir is null)
            Console.WriteLine("(sans référence : seules la taille et la consommation du flux sont vérifiées)");

        return mismatched == 0 && failed == 0 ? 0 : 1;
    }
}

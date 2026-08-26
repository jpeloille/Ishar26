namespace Ishar.Vm;

/// <summary>La disposition du clavier, choisie par <c>START.STP</c>.</summary>
public enum Disposition
{
    /// <summary>Français — <c>KA</c>, <c>cs:[0x574] = 0</c>.</summary>
    Azerty,

    /// <summary>Anglais — <c>KQ</c>, <c>cs:[0x574] = 1</c> : la table telle qu'elle est bâtie.</summary>
    Qwerty,

    /// <summary>Allemand — <c>KZ</c>, <c>cs:[0x574] = 2</c>.</summary>
    Qwertz,
}

/// <summary>
/// Le clavier de la machine : la routine d'interruption <c>09h</c> de
/// <c>START.EXE</c> (<c>IMG:01072</c>) et ses tables.
/// </summary>
/// <remarks>
/// <para>
/// Le jeu n'utilise pas le tampon du BIOS — il l'écrase à chaque touche
/// (<c>IMG:010B5</c> recopie la queue sur la tête de <c>0040:001A</c>). Il lit le
/// port <c>0x60</c> lui-même et traduit le code d'analyse par une table :
/// </para>
/// <code>
/// bl = code &amp; 0x7F ; bx = bl - 1              ; l'index est le code MOINS UN
/// enfoncement : cs:[bx+0x31A] = 1 ; al = cs:[bx+0x4BE]
///               si al != 0xFE  ->  cs:[0x318] = al
/// relâchement : cs:[bx+0x31A] = 0 ; al = cs:[bx+0x4BE]
///               si al != 0xFE  ->  cs:[0x318] = 0
/// </code>
/// <para>
/// <c>0xFE</c> marque les modificateurs : ils changent l'état de la touche mais
/// pas le code rapporté. <c>0xFF</c> marque un code sans correspondance. Au delà
/// du code <c>0x70</c> rien n'est retenu.
/// </para>
/// <para>
/// Les codes rendus sont de l'<b>ASCII</b> — <c>0x1B</c> pour Échap, <c>0x0D</c>
/// pour Entrée — sauf les touches de fonction, à <c>0xBB</c>..<c>0xC4</c>. C'est
/// bien dans cet espace que le script compare : la boucle d'attente du titre
/// teste <c>inkey == 0x1B</c>, et un raccourci teste <c>0x78</c> (« x »).
/// </para>
/// </remarks>
public sealed class Clavier
{
    /// <summary>Nombre de codes d'analyse suivis (<c>IMG:01088</c> : <c>cmp bx, 0x70</c>).</summary>
    public const int Codes = 0x70;

    /// <summary>Marque d'un modificateur : il ne rapporte aucun code.</summary>
    private const byte Modificateur = 0xFE;

    /// <summary>La table sans majuscule, <c>cs:[0x4BE]</c>, indexée par code − 1.</summary>
    private static readonly byte[] BaseMinuscules =
    [
        0x1B, 0x26, 0x82, 0x22, 0x27, 0x28, 0x60, 0x8A, 0x21, 0x87, 0x85, 0x29,
        0x2D, 0x08, 0x09, 0x71, 0x77, 0x65, 0x72, 0x74, 0x79, 0x75, 0x69, 0x6F,
        0x70, 0x5E, 0x24, 0x0D, 0xFE, 0x61, 0x73, 0x64, 0x66, 0x67, 0x68, 0x6A,
        0x6B, 0x6C, 0x3B, 0x97, 0xE6, 0xFE, 0x3C, 0x7A, 0x78, 0x63, 0x76, 0x62,
        0x6E, 0x6D, 0x3B, 0x2E, 0x2F, 0xFE, 0x2A, 0xFE, 0x20, 0xFE, 0xBB, 0xBC,
        0xBD, 0xBE, 0xBF, 0xC0, 0xC1, 0xC2, 0xC3, 0xC4, 0xFF, 0xFF, 0x37, 0x38,
        0x39, 0x2D, 0x34, 0x35, 0x36, 0x2B, 0x31, 0x32, 0x33, 0x30, 0x2E, 0xFF,
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF, 0xFF, 0xFF, 0xFF,
    ];

    /// <summary>La table avec majuscule, <c>cs:[0x43E]</c> — la saisie de texte s'en sert.</summary>
    private static readonly byte[] BaseMajuscules =
    [
        0x1B, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x30, 0xF8,
        0x5F, 0x08, 0x0F, 0x51, 0x57, 0x45, 0x52, 0x54, 0x59, 0x55, 0x49, 0x4F,
        0x50, 0xFE, 0x2A, 0x0D, 0xFE, 0x41, 0x53, 0x44, 0x46, 0x47, 0x48, 0x4A,
        0x4B, 0x4C, 0x3A, 0x25, 0x9C, 0xFE, 0x3E, 0x5A, 0x58, 0x43, 0x56, 0x42,
        0x4E, 0x4D, 0x3C, 0x3E, 0x3F, 0xFE, 0x00, 0xFE, 0x20, 0xFE, 0xBB, 0xBC,
        0xBD, 0xBE, 0xBF, 0xC0, 0xC1, 0xC2, 0xC3, 0xC4, 0xFF, 0xFF, 0x37, 0x38,
        0x39, 0x2D, 0x34, 0x35, 0x36, 0x2B, 0x31, 0x32, 0x33, 0x30, 0x2E, 0xFF,
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF, 0xFF, 0xFF, 0xFF,
    ];

    // Les correctifs de disposition (IMG:01004 et IMG:01013) : 0x29 octets
    // recopiés à l'index 0x0E, soit les codes 0x0F à 0x37 — les trois rangées
    // de lettres. La rangée des chiffres n'est jamais corrigée : elle reste
    // française même en QWERTY, ce que le binaire fait tel quel.
    private const int DebutCorrectif = 0x0E;

    /// <summary>AZERTY sans majuscule — <c>cs:[0x3C3]</c>.</summary>
    private static readonly byte[] AzertyMinuscules =
    [
        0x09, 0x61, 0x7A, 0x65, 0x72, 0x74, 0x79, 0x75, 0x69, 0x6F, 0x70, 0x5E,
        0x24, 0x0D, 0xFE, 0x71, 0x73, 0x64, 0x66, 0x67, 0x68, 0x6A, 0x6B, 0x6C,
        0x6D, 0x97, 0xE6, 0xFE, 0x3C, 0x77, 0x78, 0x63, 0x76, 0x62, 0x6E, 0x2C,
        0x3B, 0x3A, 0x3D, 0xFE, 0x2A,
    ];

    /// <summary>AZERTY avec majuscule — <c>cs:[0x39A]</c>.</summary>
    private static readonly byte[] AzertyMajuscules =
    [
        0x0F, 0x41, 0x5A, 0x45, 0x52, 0x54, 0x59, 0x55, 0x49, 0x4F, 0x50, 0xFE,
        0x2A, 0x0D, 0xFE, 0x51, 0x53, 0x44, 0x46, 0x47, 0x48, 0x4A, 0x4B, 0x4C,
        0x4D, 0x25, 0x9C, 0xFE, 0x3E, 0x57, 0x58, 0x43, 0x56, 0x42, 0x4E, 0x3F,
        0x2E, 0x2F, 0x2B, 0xFE, 0x00,
    ];

    /// <summary>QWERTZ sans majuscule — <c>cs:[0x415]</c>.</summary>
    private static readonly byte[] QwertzMinuscules =
    [
        0x09, 0x71, 0x77, 0x65, 0x72, 0x74, 0x7A, 0x75, 0x69, 0x6F, 0x70, 0x5E,
        0x24, 0x0D, 0xFE, 0x61, 0x73, 0x64, 0x66, 0x67, 0x68, 0x6A, 0x6B, 0x6C,
        0x3B, 0x97, 0xE6, 0xFE, 0x3C, 0x79, 0x78, 0x63, 0x76, 0x62, 0x6E, 0x6D,
        0x3B, 0x2E, 0x2F, 0xFE, 0x2A,
    ];

    /// <summary>QWERTZ avec majuscule — <c>cs:[0x3EC]</c>.</summary>
    private static readonly byte[] QwertzMajuscules =
    [
        0x0F, 0x51, 0x57, 0x45, 0x52, 0x54, 0x5A, 0x55, 0x49, 0x4F, 0x50, 0xFE,
        0x2A, 0x0D, 0xFE, 0x41, 0x53, 0x44, 0x46, 0x47, 0x48, 0x4A, 0x4B, 0x4C,
        0x3A, 0x25, 0x9C, 0xFE, 0x3E, 0x59, 0x58, 0x43, 0x56, 0x42, 0x4E, 0x4D,
        0x3C, 0x3E, 0x3F, 0xFE, 0x00,
    ];

    private readonly byte[] _minuscules = new byte[Codes];
    private readonly byte[] _majuscules = new byte[Codes];
    private readonly bool[] _enfoncees = new bool[Codes];      // cs:[0x31A]

    /// <summary>Monte le clavier dans la disposition demandée (<c>IMG:00FDD</c>).</summary>
    public Clavier(Disposition disposition = Disposition.Azerty)
    {
        Array.Copy(BaseMinuscules, _minuscules, Codes);
        Array.Copy(BaseMajuscules, _majuscules, Codes);

        var (min, maj) = disposition switch
        {
            Disposition.Azerty => (AzertyMinuscules, AzertyMajuscules),
            Disposition.Qwertz => (QwertzMinuscules, QwertzMajuscules),
            _ => (Array.Empty<byte>(), Array.Empty<byte>()),   // QWERTY : la table telle quelle
        };

        if (min.Length > 0)
        {
            Array.Copy(min, 0, _minuscules, DebutCorrectif, min.Length);
            Array.Copy(maj, 0, _majuscules, DebutCorrectif, maj.Length);
        }

        Disposition = disposition;
    }

    /// <summary>La disposition en vigueur.</summary>
    public Disposition Disposition { get; }

    /// <summary>
    /// Le code de la dernière touche — <c>cs:[0x318]</c>, ce que rend le mode
    /// <c>oinkey</c>. Zéro quand la touche est relâchée.
    /// </summary>
    public byte Derniere { get; private set; }

    /// <summary>
    /// Les drapeaux de modification, tels que <c>INT 16h AH=02h</c> les rend,
    /// masqués par <c>0x1F</c> (<c>IMG:01437</c>) : bit 0 majuscule droite,
    /// 1 majuscule gauche, 2 contrôle, 3 alternative, 4 arrêt défilement.
    /// </summary>
    public byte Modificateurs { get; set; }

    /// <summary>Vrai tant que le code d'analyse est enfoncé (<c>cs:[0x31A]</c>).</summary>
    public bool Enfoncee(int code) =>
        code is > 0 and <= Codes && _enfoncees[code - 1];

    /// <summary>Le caractère d'un code d'analyse, majuscule ou non.</summary>
    public byte Caractere(int code, bool majuscule)
    {
        if (code is <= 0 or > Codes)
            return 0xFF;

        return (majuscule ? _majuscules : _minuscules)[code - 1];
    }

    /// <summary><c>IMG:01082</c> — enfoncement d'un code d'analyse.</summary>
    public void Enfoncer(byte code)
    {
        var index = (code & 0x7F) - 1;
        if (index is < 0 or >= Codes)
            return;

        _enfoncees[index] = true;
        var c = _minuscules[index];
        if (c != Modificateur)
            Derniere = c;
    }

    /// <summary><c>IMG:010A0</c> — relâchement : le code rapporté retombe à zéro.</summary>
    public void Relacher(byte code)
    {
        var index = (code & 0x7F) - 1;
        if (index is < 0 or >= Codes)
            return;

        _enfoncees[index] = false;
        if (_minuscules[index] != Modificateur)
            Derniere = 0;
    }

    /// <summary>
    /// Le code d'analyse qui produit ce caractère, ou zéro s'il n'y en a pas.
    /// </summary>
    /// <remarks>
    /// Sert au banc d'essai : les deux interprètes comparés se donnent une
    /// touche par son <b>code rendu</b> — de l'ASCII, le même des deux côtés —
    /// alors que le nôtre part du code d'analyse. Cette recherche inverse fait
    /// le lien en passant par la vraie table, donc sans court-circuiter l'ISR.
    /// </remarks>
    public byte CodeAnalysePour(byte caractere)
    {
        for (var i = 0; i < Codes; i++)
            if (_minuscules[i] == caractere)
                return (byte)(i + 1);

        return 0;
    }

    /// <summary>Oublie tout — au changement de scène, ou pour les essais.</summary>
    public void Vider()
    {
        Array.Clear(_enfoncees);
        Derniere = 0;
        Modificateurs = 0;
    }
}

namespace Ishar.Vm;

/// <summary>Nature d'un opcode vis-à-vis du décodage statique.</summary>
public enum OpcodeKind
{
    /// <summary>Entrée inutilisée : le gestionnaire est un <c>ret</c> nu. Non-opération légale.</summary>
    Unused,

    /// <summary>Consommation connue, séquence dans <c>Shape</c>.</summary>
    Simple,

    /// <summary>Lit une chaîne terminée par zéro dans le flux (FINDINGS-SUITE §C).</summary>
    String,

    /// <summary>
    /// Opcode <c>2E</c> : opérande, octet de compte, bourrage d'alignement sur mot
    /// pair, puis table de 4 × (compte + 1) octets (FINDINGS-SUITE §K, <c>IMG:5738</c>).
    /// </summary>
    AlignedTable,

    /// <summary>Consommation non tranchée — chemins discordants ou comptes multiples.</summary>
    Ambiguous,
}

/// <summary>
/// Une entrée de la table de dispatch <c>IMG:0x0024</c>.
/// </summary>
/// <param name="Handler">Adresse du gestionnaire dans l'image dépaquetée.</param>
/// <param name="Operands">Appels au décodeur d'opérandes (minimum si ambigu).</param>
/// <param name="DirectBytes">Octets lus directement (minimum si ambigu).</param>
/// <param name="Kind">Voir <see cref="OpcodeKind"/>.</param>
/// <param name="Shape">
/// Séquence <b>ordonnée</b> de consommation : <c>o</c> = un opérande,
/// <c>d&lt;N&gt;</c> = N octets directs. L'ordre est lu dans le gestionnaire —
/// 38 opcodes consomment leur opérande <b>avant</b> leurs octets directs
/// (l'opcode <c>5A</c> : <c>call 69A6</c> à <c>IMG:05359</c> puis <c>lodsw</c> à
/// <c>IMG:05369</c>), l'hypothèse inverse désynchronise.
/// </param>
public readonly record struct OpcodeInfo(
    ushort Handler, int Operands, int DirectBytes, OpcodeKind Kind, string Shape);

/// <summary>
/// Les 256 opcodes de la machine virtuelle.
/// </summary>
/// <remarks>
/// Généré depuis <c>out/opcode_operands2.json</c> (comptes, <c>count_operands2.py</c>)
/// et <c>out/opcode_shapes.json</c> (séquences ordonnées, <c>gen_shapes.py</c>).
/// Ne pas éditer à la main : régénérer.
/// </remarks>
public static class OpcodeTable
{
    /// <summary>Base de la table de dispatch, indexée par <c>opcode * 2</c> (<c>IMG:026EB</c>).</summary>
    public const int DispatchBase = 0x0024;

    /// <summary>Description des 256 opcodes, indexée par la valeur de l'opcode.</summary>
    public static readonly OpcodeInfo[] All =
    [
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x26FA, 0, 0, OpcodeKind.Unused, ""),
        new(0x26FB, 0, 0, OpcodeKind.Unused, ""),
        new(0x26FC, 0, 0, OpcodeKind.Unused, ""),
        new(0x0022, 0, 0, OpcodeKind.Unused, ""),
        new(0x26FE, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x2711, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x2723, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x2736, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x273B, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x273F, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x2802, 0, 0, OpcodeKind.Unused, ""),
        new(0x2803, 0, 0, OpcodeKind.Unused, ""),
        new(0x2804, 0, 0, OpcodeKind.Unused, ""),
        new(0x2805, 0, 0, OpcodeKind.Unused, ""),
        new(0x2806, 0, 0, OpcodeKind.Unused, ""),
        new(0x2807, 0, 0, OpcodeKind.Unused, ""),
        new(0x2808, 0, 0, OpcodeKind.Simple, ""),
        new(0x2885, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x2890, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x289C, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x28A9, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x28B4, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x28C0, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x28CD, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x28D8, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x28E4, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x28F1, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x28FC, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x2908, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x2915, 1, 1, OpcodeKind.Simple, "o,d1"),
        new(0x2937, 1, 0, OpcodeKind.Simple, "o"),
        new(0x293D, 1, 1, OpcodeKind.Simple, "o,d1"),
        new(0x295F, 1, 1, OpcodeKind.Simple, "o,d1"),
        new(0x2969, 0, 0, OpcodeKind.Unused, ""),
        new(0x296A, 0, 0, OpcodeKind.Unused, ""),
        new(0x2A92, 1, 0, OpcodeKind.Simple, "o"),
        new(0x2A9F, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x2AB1, 1, 0, OpcodeKind.Simple, "o"),
        new(0x2ACE, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x2AE2, 1, 0, OpcodeKind.Simple, "o"),
        new(0x5713, 0, 4, OpcodeKind.Simple, "d4"),
        new(0x2AFC, 1, 0, OpcodeKind.Simple, "o"),
        new(0x2837, 0, 1, OpcodeKind.Ambiguous, "d1"),
        new(0x2850, 0, 2, OpcodeKind.Ambiguous, "d2"),
        new(0x286A, 0, 3, OpcodeKind.Ambiguous, "d3"),
        new(0x5738, 1, 1, OpcodeKind.AlignedTable, ""),
        new(0x5768, 1, 5, OpcodeKind.Ambiguous, "o,d5"),
        new(0x2744, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x2749, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x27B9, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x27BD, 0, 0, OpcodeKind.Simple, ""),
        new(0x67B5, 1, 0, OpcodeKind.Simple, "o"),
        new(0x5798, 1, 0, OpcodeKind.Simple, "o"),
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x2E9B, 3, 0, OpcodeKind.Simple, "o,o,o"),
        new(0x2EC0, 3, 0, OpcodeKind.Simple, "o,o,o"),
        new(0x2E94, 0, 0, OpcodeKind.Simple, ""),
        new(0x2E93, 0, 0, OpcodeKind.Simple, ""),
        new(0x2CCE, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x2DE5, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x57C1, 1, 0, OpcodeKind.Simple, "o"),
        new(0x57B0, 0, 0, OpcodeKind.Simple, ""),
        new(0x2CE2, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x2D80, 1, 0, OpcodeKind.Ambiguous, "o,d2"),
        new(0x2D94, 0, 0, OpcodeKind.Simple, ""),
        new(0x2D98, 0, 0, OpcodeKind.Simple, ""),
        new(0x2DA7, 0, 0, OpcodeKind.Ambiguous, "d2"),
        new(0x2DBD, 2, 0, OpcodeKind.String, "d2,o"), // charger_ressource(u16 id, "nom") — IMG:2DBD
        new(0x2DED, 0, 3, OpcodeKind.Simple, "d35"), // définir élément affichable : id, octet, 32 o de descripteur — IMG:2DED
        new(0x2EF3, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x333F, 1, 0, OpcodeKind.Ambiguous, "o,d10"),
        new(0x336F, 5, 0, OpcodeKind.Ambiguous, "o,o,o,o,o,d10"),
        new(0x3AAE, 0, 0, OpcodeKind.Simple, ""),
        new(0x3A84, 1, 0, OpcodeKind.Simple, "o"),
        new(0x3B86, 3, 0, OpcodeKind.Simple, "o,o,o"),
        new(0x3B9C, 3, 0, OpcodeKind.Simple, "o,o,o"),
        new(0x325F, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x3279, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x3ADB, 0, 0, OpcodeKind.Simple, ""),
        new(0x48B5, 1, 0, OpcodeKind.Simple, "o"),
        new(0x48BD, 0, 0, OpcodeKind.Simple, ""),
        new(0x4A15, 4, 1, OpcodeKind.Simple, "o,o,o,o,d1"),
        new(0x4AE1, 4, 1, OpcodeKind.Simple, "o,o,o,o,d1"),
        new(0x4B17, 5, 1, OpcodeKind.Simple, "o,o,o,o,o,d1"),
        new(0x4B59, 5, 1, OpcodeKind.Simple, "o,o,o,o,o,d1"),
        new(0x4B8F, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x4BA4, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x551A, 2, 1, OpcodeKind.Simple, "o,o,d1"),
        new(0x5353, 1, 3, OpcodeKind.Simple, "o,d3"),
        new(0x5274, 2, 1, OpcodeKind.Simple, "o,o,d1"),
        new(0x55DC, 3, 1, OpcodeKind.Simple, "o,o,o,d1"),
        new(0x5594, 2, 3, OpcodeKind.Simple, "o,o,d3"),
        new(0x556B, 3, 1, OpcodeKind.Simple, "o,o,o,d1"),
        new(0x3C3B, 1, 0, OpcodeKind.Ambiguous, "o,d1"),
        new(0x4BC4, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x57D9, 2, 1, OpcodeKind.Simple, "d1,o,o"),
        new(0x58A1, 0, 0, OpcodeKind.Simple, ""),
        new(0x5898, 0, 0, OpcodeKind.Simple, ""),
        new(0x58AD, 0, 0, OpcodeKind.Simple, ""),
        new(0x58A7, 0, 0, OpcodeKind.Simple, ""),
        new(0x588A, 0, 0, OpcodeKind.Simple, ""),
        new(0x570B, 0, 0, OpcodeKind.Simple, ""),
        new(0x591E, 1, 0, OpcodeKind.Simple, "o"),
        new(0x5B6C, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x58B3, 1, 0, OpcodeKind.Simple, "o"),
        new(0x5DB8, 4, 0, OpcodeKind.Ambiguous, "o,o,o,o,o"),
        new(0x5DFF, 4, 0, OpcodeKind.Ambiguous, "o,o,o,o,d16"),
        new(0x5EA7, 4, 0, OpcodeKind.Simple, "o,o,o,o"),
        new(0x60D0, 4, 0, OpcodeKind.Simple, "o,o,o,o"),
        new(0x58BC, 0, 4, OpcodeKind.Ambiguous, "d5"),
        new(0x637F, 0, 2, OpcodeKind.String, "d3"), // open() — IMG:637F ; 0xFF = pas de chaîne
        new(0x63A8, 0, 0, OpcodeKind.Simple, ""),
        new(0x63AB, 0, 2, OpcodeKind.String, "d3"), // close() — IMG:63AB
        new(0x63BA, 0, 0, OpcodeKind.String, "d1"), // IMG:63BA
        new(0x63C5, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x63DE, 1, 0, OpcodeKind.Simple, "o"),
        new(0x63F8, 0, 0, OpcodeKind.String, "d1"), // IMG:63F8
        new(0x6408, 0, 4, OpcodeKind.Ambiguous, "d4"),
        new(0x643C, 0, 4, OpcodeKind.Ambiguous, "d10"),
        new(0x649A, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x64C2, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x64C9, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x64D0, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x65C6, 1, 0, OpcodeKind.Simple, "o"),
        new(0x65D8, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x65E9, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x65FA, 1, 0, OpcodeKind.Simple, "o"),
        new(0x6603, 1, 0, OpcodeKind.Simple, "o"),
        new(0x67AE, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x3678, 1, 0, OpcodeKind.Simple, "o"),
        new(0x660D, 0, 0, OpcodeKind.Simple, ""),
        new(0x662E, 0, 0, OpcodeKind.Simple, ""),
        new(0x6649, 0, 0, OpcodeKind.Simple, ""),
        new(0x665C, 1, 0, OpcodeKind.Simple, "o"),
        new(0x675D, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x6789, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x6797, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x68B6, 1, 0, OpcodeKind.Simple, "o"),
        new(0x692A, 1, 0, OpcodeKind.Simple, "o"),
        new(0x4A57, 1, 1, OpcodeKind.Simple, "o,d1"),
        new(0x4A9C, 2, 1, OpcodeKind.Simple, "o,o,d1"),
        new(0x3BB2, 0, 0, OpcodeKind.Simple, ""),
        new(0x679D, 0, 2, OpcodeKind.Simple, "d7"),
        new(0x67A8, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x50BD, 1, 1, OpcodeKind.Simple, "o,d1"),
        new(0x510F, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x6219, 6, 0, OpcodeKind.Simple, "o,o,o,o,o,o"),
        new(0x629B, 1, 0, OpcodeKind.Simple, "o"),
        new(0x60EB, 1, 0, OpcodeKind.Simple, "o"),
        new(0x60DD, 1, 0, OpcodeKind.Simple, "o"),
        new(0x3339, 0, 0, OpcodeKind.Simple, ""),
        new(0x332D, 0, 0, OpcodeKind.Simple, ""),
        new(0x3333, 0, 0, OpcodeKind.Simple, ""),
        new(0x51AF, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x62BB, 5, 0, OpcodeKind.Ambiguous, "o,o,o,o,o,d16"),
        new(0x6370, 5, 0, OpcodeKind.Ambiguous, "o,o,o,o,o,d16"),
        new(0x368F, 0, 0, OpcodeKind.Simple, ""),
        new(0x3695, 0, 0, OpcodeKind.Simple, ""),
        new(0x6379, 0, 0, OpcodeKind.Simple, ""),
        new(0x3BCE, 0, 0, OpcodeKind.Simple, ""),
        new(0x4967, 1, 1, OpcodeKind.Simple, "o,d1"),
        new(0x49A2, 2, 1, OpcodeKind.Simple, "o,o,d1"),
        new(0x49DD, 2, 1, OpcodeKind.Simple, "o,o,d1"),
        new(0x33A3, 1, 0, OpcodeKind.Ambiguous, "o,d10"),
        new(0x33B7, 5, 0, OpcodeKind.Ambiguous, "o,o,o,o,o,d10"),
        new(0x33CB, 1, 0, OpcodeKind.Ambiguous, "o,d10"),
        new(0x33DC, 5, 0, OpcodeKind.Ambiguous, "o,o,o,o,o,d10"),
        new(0x3401, 1, 0, OpcodeKind.Ambiguous, "o,d10"),
        new(0x33EC, 5, 0, OpcodeKind.Ambiguous, "o,o,o,o,o,d10"),
        new(0x6210, 6, 0, OpcodeKind.Simple, "o,o,o,o,o,o"),
        new(0x48C4, 1, 0, OpcodeKind.Simple, "o"),
        new(0x2CA5, 3, 0, OpcodeKind.Simple, "o,o,o"),
        new(0x2CBC, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x29C4, 0, 0, OpcodeKind.Simple, ""),
        new(0x29B5, 0, 0, OpcodeKind.Simple, ""),
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x26F9, 0, 0, OpcodeKind.Unused, ""),
        new(0x2A6B, 1, 0, OpcodeKind.Simple, "o"),
        new(0x2A5E, 1, 0, OpcodeKind.Simple, "o"),
        new(0x2A85, 1, 0, OpcodeKind.Simple, "o"),
        new(0x2A78, 1, 0, OpcodeKind.Simple, "o"),
        new(0x296B, 5, 0, OpcodeKind.Simple, "o,o,o,o,o"),
        new(0x65CF, 1, 0, OpcodeKind.Simple, "o"),
        new(0x5C08, 1, 0, OpcodeKind.Ambiguous, "o,d32"), // opérande + 32 o — palette ST ?
        new(0x5B8B, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x5B92, 2, 0, OpcodeKind.Ambiguous, "o,o,d768"), // 2 opérandes + 768 o — palette VGA 256 couleurs
        new(0x2994, 4, 0, OpcodeKind.Simple, "o,o,o,o"),
        new(0x2EFF, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x2F41, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x2F21, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x2F61, 0, 0, OpcodeKind.Ambiguous, "o,o,o"),
        new(0x2F8F, 0, 0, OpcodeKind.Ambiguous, "o,o,o"),
        new(0x3025, 2, 0, OpcodeKind.Ambiguous, "o,o,o"),
        new(0x3052, 1, 0, OpcodeKind.Simple, "o"),
        new(0x3680, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x31EB, 0, 0, OpcodeKind.Unused, ""),
        new(0x31EC, 0, 0, OpcodeKind.Unused, ""),
        new(0x515F, 1, 1, OpcodeKind.Simple, "o,d1"),
        new(0x543B, 1, 3, OpcodeKind.Simple, "o,d3"),
        new(0x55B8, 2, 3, OpcodeKind.Simple, "o,o,d3"),
        new(0x61A1, 3, 0, OpcodeKind.Simple, "o,o,o"),
        new(0x6198, 3, 0, OpcodeKind.Simple, "o,o,o"),
        new(0x36C8, 1, 0, OpcodeKind.Simple, "o"),
        new(0x369B, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x5D1C, 6, 0, OpcodeKind.Simple, "o,o,o,o,o,o"),
        new(0x5D75, 8, 0, OpcodeKind.Simple, "o,o,o,o,o,o,o,o"),
        new(0x5F00, 0, 0, OpcodeKind.Unused, ""),
        new(0x6DA5, 0, 0, OpcodeKind.Unused, ""),
        new(0x62B7, 1, 0, OpcodeKind.Simple, "o"),
        new(0x36D0, 4, 0, OpcodeKind.Simple, "o,o,o,o"),
        new(0x58D5, 1, 0, OpcodeKind.Simple, "o"),
        new(0x58CE, 2, 0, OpcodeKind.Simple, "o,o"),
        new(0x6DA6, 1, 0, OpcodeKind.Simple, "o"),
        new(0x6DAA, 1, 0, OpcodeKind.Simple, "o"),
        new(0x3AA4, 0, 0, OpcodeKind.Simple, ""),
        new(0x3AD1, 0, 0, OpcodeKind.Simple, ""),
        new(0x3A7A, 0, 0, OpcodeKind.Simple, ""),
        new(0x2D76, 0, 0, OpcodeKind.Simple, ""),
        new(0x3225, 6, 0, OpcodeKind.Simple, "o,o,o,o,o,o"),
        new(0x31ED, 4, 0, OpcodeKind.Simple, "o,o,o,o"),
        new(0x4BCD, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x7D4E, 2, 0, OpcodeKind.Ambiguous, "o,o,d4"),
        new(0x306E, 7, 2, OpcodeKind.Ambiguous, "d2,o,o,o,o,o,o,o"),
        new(0x30E5, 6, 2, OpcodeKind.Ambiguous, "d2,o,o,o,o,o,o"),
        new(0x3142, 4, 2, OpcodeKind.Ambiguous, "d2,o,o,o,o"),
        new(0x58E5, 1, 0, OpcodeKind.Ambiguous, "o,d768"), // opérande + 768 o — palette VGA 256 couleurs
        new(0x69C7, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x69CC, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x69D0, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x69E3, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x69ED, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x69F4, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x6A2D, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x6A16, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6A23, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6A52, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x6A5E, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x6A67, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6AA6, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6A8B, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x6A9A, 0, 1, OpcodeKind.Simple, "d1"),
        new(0x6ACD, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6ADC, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6AE8, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x6B32, 0, 3, OpcodeKind.Simple, "d3"),
        new(0x6B0B, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6B20, 0, 2, OpcodeKind.Simple, "d2"),
        new(0x6B5C, 0, 4, OpcodeKind.Simple, "d4"),
        new(0x6B74, 0, 4, OpcodeKind.Simple, "d4"),
        new(0x6B89, 0, 5, OpcodeKind.Simple, "d5"),
        new(0x6BF6, 0, 5, OpcodeKind.Simple, "d5"),
    ];

    /// <summary>Recompte les opcodes par nature, pour contrôle.</summary>
    public static (int simple, int str, int ambiguous, int unused) Census()
    {
        int s = 0, t = 0, a = 0, u = 0;
        foreach (var e in All)
            switch (e.Kind)
            {
                case OpcodeKind.Simple or OpcodeKind.AlignedTable: s++; break;
                case OpcodeKind.String: t++; break;
                case OpcodeKind.Ambiguous: a++; break;
                default: u++; break;
            }

        return (s, t, a, u);
    }

    /// <summary>
    /// Le nom d'origine de chaque opcode, indexé par sa valeur.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La VM d'Ishar s'appelle <b>ALIS</b> — « Actor Language Integrated System ».
    /// Silmarils l'a portée sur Atari ST, Amiga, Macintosh et PC en gardant le
    /// même bytecode : les <c>.IO</c> du PC sont la compilation du même langage
    /// que les <c>.AO</c> de l'Amiga. Le jeu de 256 opcodes est donc commun, et
    /// ces noms sont ceux du projet <c>maestun/alis</c>, qui les a relevés sur
    /// les versions 68000. Ce projet est sous licence MIT (© maestun) ; seuls
    /// les noms d'opcodes en sont repris.
    /// </para>
    /// <para>
    /// Ils servent de <b>second témoin</b>, pas d'autorité : en cas de désaccord
    /// avec <c>START.EXE</c>, c'est le binaire PC qui tranche. Leur intérêt
    /// immédiat est de rendre lisible ce que la trace franchit — <c>op_33</c>
    /// ne dit rien, <c>cleave</c> dit qu'on quitte une sous-routine.
    /// </para>
    /// </remarks>
    public static readonly string[] Names =
    [
        "cnul", "cesc1", "cesc2", "cesc3",   // 00
        "cbreakpt", "cjsr8", "cjsr16", "cjsr24",   // 04
        "cjmp8", "cjmp16", "cjmp24", "cjsrabs",   // 08
        "cjmpabs", "cjsrind16", "cjsrind24", "cjmpind16",   // 0C
        "cjmpind24", "cret", "cbz8", "cbz16",   // 10
        "cbz24", "cbnz8", "cbnz16", "cbnz24",   // 14
        "cbeq8", "cbeq16", "cbeq24", "cbne8",   // 18
        "cbne16", "cbne24", "cstore", "ceval",   // 1C
        "cadd", "csub", "cmul", "cdiv",   // 20
        "cvprint", "csprinti", "csprinta", "clocate",   // 24
        "ctab", "cdim", "crandom", "cloop8",   // 28
        "cloop16", "cloop24", "cswitch1", "cswitch2",   // 2C
        "cstart8", "cstart16", "cstart24", "cleave",   // 30
        "cprotect", "casleep", "cclock", "cnul",   // 34
        "cscmov", "cscset", "cclipping", "cswitching",   // 38
        "cwlive", "cunload", "cwakeup", "csleep",   // 3C
        "clive", "ckill", "cstop", "cstopret",   // 40
        "cexit", "cload", "cdefsc", "cscreen",   // 44
        "cput", "cputnat", "cerase", "cerasen",   // 48
        "cset", "cmov", "copensc", "cclosesc",   // 4C
        "cerasall", "cforme", "cdelforme", "ctstmov",   // 50
        "ctstset", "cftstmov", "cftstset", "csuccent",   // 54
        "cpredent", "cnearent", "cneartyp", "cnearmat",   // 58
        "cviewent", "cviewtyp", "cviewmat", "corient",   // 5C
        "crstent", "csend", "cscanon", "cscanoff",   // 60
        "cinteron", "cinteroff", "cscanclr", "callentity",   // 64
        "cpalette", "cdefcolor", "ctiming", "czap",   // 68
        "cexplode", "cding", "cnoise", "cinitab",   // 6C
        "cfopen", "cfclose", "cfcreat", "cfdel",   // 70
        "cfreadv", "cfwritev", "cfwritei", "cfreadb",   // 74
        "cfwriteb", "cplot", "cdraw", "cbox",   // 78
        "cboxf", "cink", "cpset", "cpmove",   // 7C
        "cpmode", "cpicture", "cxyscroll", "clinking",   // 80
        "cmouson", "cmousoff", "cmouse", "cdefmouse",   // 84
        "csetmouse", "cdefvect", "csetvect", "cnul",   // 88
        "capproach", "cescape", "cvtstmov", "cvftstmov",   // 8C
        "cvmov", "cdefworld", "cworld", "cfindmat",   // 90
        "cfindtyp", "cmusic", "cdelmusic", "ccadence",   // 94
        "csetvolum", "cxinv", "cxinvon", "cxinvoff",   // 98
        "clistent", "csound", "cmsound", "credon",   // 9C
        "credoff", "cdelsound", "cwmov", "cwtstmov",   // A0
        "cwftstmov", "ctstform", "cxput", "cxputat",   // A4
        "cmput", "cmputat", "cmxput", "cmxputat",   // A8
        "cmmusic", "cmforme", "csettime", "cgettime",   // AC
        "cvinput", "csinput", "casleepfar", "casleepon",   // B0
        "casleepoff", "crunfilm", "cvpicprint", "cspicprint",   // B4
        "cvputprint", "csputprint", "cfont", "cpaper",   // B8
        "ctoblack", "cmovcolor", "ctopalet", "cnumput",   // BC
        "cscheart", "cscpos", "cscsize", "cschoriz",   // C0
        "cscvertic", "cscreduce", "cscscale", "creducing",   // C4
        "cscmap", "cscdump", "cfindcla", "cnearcla",   // C8
        "cviewcla", "cinstru", "cminstru", "cordspr",   // CC
        "calign", "cbackstar", "cstarring", "cengine",   // D0
        "cautobase", "cquality", "chsprite", "cselpalet",   // D4
        "clinepalet", "cautomode", "cautofile", "ccancel",   // D8
        "ccancall", "ccancen", "cblast", "cscback",   // DC
        "cscrolpage", "cmatent", "cshrink", "cdefmap",   // E0
        "csetmap", "cputmap", "csavepal", "csczoom",   // E4
        "ctexmap", "calloctab", "cfreetab", "cscantab",   // E8
        "cneartab", "cscsun", "cdarkpal", "cscdark",   // EC
        "caset", "camov", "cscaset", "cscamov",   // F0
        "cscfollow", "cscview", "cfilm", "cwalkmap",   // F4
        "catstmap", "cavtstmov", "cavmov", "caim",   // F8
        "cpointpix", "cchartmap", "cscsky", "czoom",   // FC
    ];

    /// <summary>Le nom d'origine de l'opcode, ou <c>op_XX</c> si la table est muette.</summary>
    public static string Name(byte op) => Names[op];
}

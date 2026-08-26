namespace Ishar.Vm;

/// <summary>Nature d'un mode du décodeur d'opérandes.</summary>
public enum ModeKind
{
    /// <summary>Entrée nulle de la table — modes <c>3C</c> et <c>3E</c>.</summary>
    Null,

    /// <summary>Feuille : consomme des octets du flux, ne récurse pas.</summary>
    Leaf,

    /// <summary>Opérateur unaire : opère sur la valeur courante, ne récurse pas.</summary>
    Unary,

    /// <summary>Opérateur binaire : récurse une fois par <c>call 69A9</c>.</summary>
    Binary,
}

/// <summary>
/// Une entrée de la table des modes, <c>IMG:0x01F2</c>.
/// </summary>
/// <param name="Handler">Adresse du gestionnaire dans l'image dépaquetée.</param>
/// <param name="Kind">Feuille, unaire, binaire ou entrée nulle.</param>
/// <param name="StreamBytes">Octets lus dans le bytecode ; <c>-1</c> pour le mode <c>04</c>, de longueur variable.</param>
/// <param name="Recursions">Nombre de sous-arbres à décoder.</param>
/// <param name="Name">Nom court, quand la sémantique est établie.</param>
public readonly record struct OperandMode(
    ushort Handler, ModeKind Kind, int StreamBytes, int Recursions, string Name);

/// <summary>
/// Le début de la table des modes — <c>IMG:69A6</c> et <c>IMG:0x01F2</c>.
/// </summary>
/// <remarks>
/// <para>
/// Ce n'est pas un décodeur d'adressage mais un <b>évaluateur d'expressions</b>
/// (FINDINGS §12). Le point d'entrée <c>IMG:69A9</c> fait <c>mov cx,dx</c> avant de
/// décoder : il range l'opérande courant puis lit un nouveau mode, ce qui permet
/// aux opérateurs de récurser. Les opérandes du bytecode sont donc des
/// <b>arbres d'expression encodés en préfixe</b>, et la taille d'un opérande n'est
/// pas une constante : elle se calcule en parcourant l'arbre.
/// </para>
/// <para>
/// La table est indexée par l'octet de mode <b>non doublé</b> (<c>mov di,ax</c> puis
/// <c>jmp cs:[di+0x1F2]</c>, <c>IMG:69AE</c>) : les octets de mode sont donc pairs.
/// </para>
/// <para>
/// <b>Cette classe n'en décrit que le début, <c>0x00</c> à <c>0x74</c>.</b> La
/// vraie table va jusqu'à <c>0xA8</c> — 85 entrées — et s'arrête là parce que
/// <c>cs:[0x29C]</c>, soit <c>0x1F2 + 0xAA</c>, est la table des DESTINATIONS.
/// Quatre tables se suivent sans séparation dans le segment de code :
/// </para>
/// <code>
/// 0x024  opcodes             231 entrées  -> 0x1F2
/// 0x1F2  modes                85 entrées  -> 0x29C
/// 0x29C  destinations         30 entrées  -> 0x2D8   (IMG:2932)
/// 0x2D8  destinations « += »  30 entrées  -> 0x314   (IMG:295A)
/// </code>
/// <para>
/// Les deux dernières sont la MÊME table lue depuis deux bases distantes de
/// <c>0x3C</c> : le « += » n'est pas un drapeau porté par le code de
/// destination, c'est une autre base. Le relevé complet — qui demande l'image
/// dépaquetée, absente d'ici — est <c>re/modes.py</c>.
/// </para>
/// <para>
/// Points d'entrée du décodeur : <c>69A6</c>, <c>699E</c>, <c>69A9</c>, <c>69AB</c>,
/// <c>69B5</c>, <c>69B8</c> — six, et non trois. <c>69B5</c> et <c>69B8</c> se
/// terminent par <c>jmp 69AB</c>, et le mode <c>38</c> appelle <c>69AB</c>
/// directement.
/// </para>
/// </remarks>
public static class OperandModes
{
    /// <summary>Base de la table dans l'image dépaquetée.</summary>
    public const int TableBase = 0x01F2;

    /// <summary>
    /// Plus grand octet de mode <b>décrit ici</b> — pas le plus grand valide,
    /// qui est <c>0xA8</c>.
    /// </summary>
    public const int MaxMode = 0x74;

    /// <summary>Le mode <c>04</c> : chaîne littérale en ligne, seul mode de longueur variable.</summary>
    public const int InlineStringMode = 0x04;

    private static readonly OperandMode[] Table = BuildTable();

    /// <summary>Décrit un octet de mode. Lève si l'octet est impair, hors table ou nul.</summary>
    public static OperandMode Describe(byte mode)
    {
        if ((mode & 1) != 0 || mode > MaxMode)
            throw new InvalidDataException($"octet de mode impair ou hors table : {mode:X2}");

        var entry = Table[mode >> 1];
        if (entry.Kind == ModeKind.Null)
            throw new InvalidDataException($"mode à entrée nulle : {mode:X2}");

        return entry;
    }

    /// <summary>Vrai si l'octet désigne un mode utilisable.</summary>
    public static bool IsValid(byte mode) =>
        (mode & 1) == 0 && mode <= MaxMode && Table[mode >> 1].Kind != ModeKind.Null;

    private static OperandMode[] BuildTable()
    {
        var t = new OperandMode[(MaxMode >> 1) + 1];

        void Set(int mode, ushort handler, ModeKind kind, int bytes, int rec, string name = "")
            => t[mode >> 1] = new OperandMode(handler, kind, bytes, rec, name);

        // -- feuilles ---------------------------------------------------------
        // 00 : immédiat 8 bits étendu au signe (cwde) ; 02 : immédiat 16 bits.
        Set(0x00, 0x69C7, ModeKind.Leaf, 1, 0, "imm8");
        Set(0x02, 0x69CC, ModeKind.Leaf, 2, 0, "imm16");

        // 04 : chaîne littérale copiée du bytecode vers ss:[0x0C58] jusqu'au zéro
        //      terminal (IMG:69D0). Seul mode de longueur variable.
        Set(0x04, 0x69D0, ModeKind.Leaf, -1, 0, "chaine");

        // Les feuilles restantes s'organisent en triplets réguliers -- octet, mot,
        // chaîne -- déclinés en direct puis indexé, relatifs à es:bp.
        Set(0x06, 0x69E3, ModeKind.Leaf, 2, 0, "var8");     // déplacement 16 bits
        Set(0x08, 0x69ED, ModeKind.Leaf, 2, 0, "var16");
        Set(0x0A, 0x69F4, ModeKind.Leaf, 2, 0, "varStr");
        Set(0x0C, 0x6A2D, ModeKind.Leaf, 2, 0, "varStr[i]");
        Set(0x0E, 0x6A16, ModeKind.Leaf, 2, 0, "var8[i]");
        Set(0x10, 0x6A23, ModeKind.Leaf, 2, 0, "var16[i]");

        Set(0x12, 0x6A52, ModeKind.Leaf, 1, 0);             // déplacement 8 bits
        Set(0x14, 0x6A5E, ModeKind.Leaf, 1, 0);
        Set(0x16, 0x6A67, ModeKind.Leaf, 1, 0);
        Set(0x18, 0x6AA6, ModeKind.Leaf, 1, 0);
        Set(0x1A, 0x6A8B, ModeKind.Leaf, 1, 0);
        Set(0x1C, 0x6A9A, ModeKind.Leaf, 1, 0);

        Set(0x1E, 0x6ACD, ModeKind.Leaf, 2, 0);
        Set(0x20, 0x6ADC, ModeKind.Leaf, 2, 0);
        Set(0x22, 0x6AE8, ModeKind.Leaf, 2, 0);
        Set(0x24, 0x6B32, ModeKind.Leaf, 2, 0);
        Set(0x26, 0x6B0B, ModeKind.Leaf, 2, 0);
        Set(0x28, 0x6B20, ModeKind.Leaf, 2, 0);

        Set(0x2A, 0x6B5C, ModeKind.Leaf, 4, 0);
        Set(0x2C, 0x6B74, ModeKind.Leaf, 4, 0);
        Set(0x2E, 0x6B89, ModeKind.Leaf, 4, 0);
        Set(0x30, 0x6BF6, ModeKind.Leaf, 4, 0);
        Set(0x32, 0x6BB7, ModeKind.Leaf, 4, 0);
        Set(0x34, 0x6BD8, ModeKind.Leaf, 4, 0);

        Set(0x3A, 0x7156, ModeKind.Leaf, 8, 0);

        // -- unaires ----------------------------------------------------------
        Set(0x36, 0x7147, ModeKind.Unary, 0, 0, "depile");    // dx=cx ; cx=ss:[bx] ; bx+=2
        Set(0x38, 0x7150, ModeKind.Unary, 0, 1);              // boucle `call 69AB / jmp` — non élucidé
        Set(0x40, 0x7140, ModeKind.Unary, 0, 0, "empile");    // bx-=2 ; ss:[bx]=dx — indice de tableau
        Set(0x60, 0x6D71, ModeKind.Unary, 0, 0, "neg");       // neg dx
        Set(0x62, 0x6D74, ModeKind.Unary, 0, 0, "abs");       // test dx,dx / jns / neg dx
        Set(0x64, 0x6D7B, ModeKind.Unary, 0, 0, "alea");      // graine = graine*0x7AB7 + 0xF881 ; dx = haut(graine*dx)
        Set(0x66, 0x6D94, ModeKind.Unary, 0, 0, "signe");     // -1 / 0 / 1
        Set(0x6A, 0x6DB4, ModeKind.Unary, 0, 0);              // call 1424 -> dx (moteur)
        Set(0x6C, 0x6DC7, ModeKind.Unary, 0, 0, "ident");     // ret nu
        Set(0x6E, 0x6DD6, ModeKind.Unary, 0, 0);              // call 1334 -> dl (moteur)
        Set(0x70, 0x6DE2, ModeKind.Unary, 0, 0, "alea2");     // graine issue de la pile d'indices
        Set(0x72, 0x5854, ModeKind.Unary, 0, 0);              // moteur
        Set(0x74, 0x6DC8, ModeKind.Unary, 0, 0);

        // -- binaires : chacun fait `call 69A9` puis combine dx et cx ----------
        Set(0x42, 0x6CC5, ModeKind.Binary, 0, 1, "et");        // and dx,cx
        Set(0x44, 0x6CCB, ModeKind.Binary, 0, 1, "ou");        // or  dx,cx
        Set(0x46, 0x6CD1, ModeKind.Binary, 0, 1, "ouex");      // xor dx,cx
        Set(0x48, 0x6CD7, ModeKind.Binary, 0, 1, "ouex_non");  // xor dx,cx / not dx
        Set(0x4A, 0x6CDF, ModeKind.Binary, 0, 1, "egal");      // -> 0xFFFF ou 0
        Set(0x4C, 0x6CED, ModeKind.Binary, 0, 1, "diff");
        Set(0x4E, 0x6CFB, ModeKind.Binary, 0, 1, "inf_eg");    // cmp cx,dx / jle
        Set(0x50, 0x6D09, ModeKind.Binary, 0, 1, "sup_eg");    // cmp cx,dx / jge
        Set(0x52, 0x6D17, ModeKind.Binary, 0, 1, "inf");       // cmp cx,dx / jl
        Set(0x54, 0x6D25, ModeKind.Binary, 0, 1, "sup");       // cmp cx,dx / jg
        Set(0x56, 0x6D33, ModeKind.Binary, 0, 1, "plus");      // add dx,cx
        Set(0x58, 0x6D39, ModeKind.Binary, 0, 1, "moins");     // cx - dx
        Set(0x5A, 0x6D41, ModeKind.Binary, 0, 1, "mod");       // idiv, reste (divisieur nul -> 1)
        Set(0x5C, 0x6D53, ModeKind.Binary, 0, 1, "div");       // idiv, quotient
        Set(0x5E, 0x6D67, ModeKind.Binary, 0, 1, "mul");       // imul

        // L'annexe B classait 68 « operateur binaire, 2 recursions ». Faux :
        // IMG:6DA2 est `not dx / ret` — un unaire sans recursion ni octet.
        Set(0x68, 0x6DA2, ModeKind.Unary, 0, 0, "non");

        // 3C et 3E : entrées nulles de la table, laissées en ModeKind.Null.
        return t;
    }

    /// <summary>Contrôle de cohérence : recompte les modes par nature.</summary>
    public static (int leaves, int unary, int binary, int nulls) Census()
    {
        int l = 0, u = 0, b = 0, n = 0;
        foreach (var e in Table)
            switch (e.Kind)
            {
                case ModeKind.Leaf: l++; break;
                case ModeKind.Unary: u++; break;
                case ModeKind.Binary: b++; break;
                default: n++; break;
            }

        return (l, u, b, n);
    }
}

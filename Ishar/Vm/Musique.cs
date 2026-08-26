namespace Ishar.Vm;

/// <summary>
/// Un timbre : un échantillon numérisé, avec ses bornes de bouclage.
/// </summary>
/// <remarks>
/// C'est un bloc de type <c>0x02</c>, celui que <c>cinstru</c> range dans la
/// table des trente-deux timbres :
/// <code>
/// [0]      type = 0x02
/// [1]      cadence nominale, en milliers (0x0A dans IBOISHAR)
/// [2..5]   longueur totale du bloc, sur quatre octets
/// [6..7]   drapeau de bouclage
/// [8..0B]  début de boucle
/// [0C..0F] fin de boucle
/// [0x10..] les échantillons, <b>deux par octet</b> : quartet de poids fort
///          d'abord, valeurs de 0 à 15 centrées sur 7,5
/// </code>
/// <para>
/// Quatre bits, et non huit — c'est ce que les données montrent sans ambiguïté.
/// Le silence du début d'un timbre s'écrit <c>78 78 78 78</c> : en quartets
/// c'est 7, 8, 7, 8, les deux valeurs qui encadrent le centre. En octets ce
/// serait un carré à pleine amplitude. Et au milieu d'un son, <c>ba a9 64 33 24
/// 6b bc a8</c> donne 11, 10, 10, 9, 6, 4, 3, 3, 2, 4, 6, 11, 11, 12, 10, 8 —
/// une oscillation lisse.
/// </para>
/// <para>
/// Mesuré sur les dix timbres de <c>IBOISHAR.IO</c>, part de l'énergie sous
/// 1 kHz : <b>86 à 96 %</b> en quartets, contre 17 à 38 % en octets. Neuf sur
/// dix tranchent dans le même sens. Le dixième (le timbre 7) ne s'explique que
/// lu en octets signés — une exception non résolue, notée au §Y.
/// </para>
/// <para>
/// Les blocs de bruitage, eux (type <c>0x01</c>, <see cref="Echantillon"/>),
/// sont bien des octets signés : leur courbe <c>0a 08 06 03 ff fb f7 f3</c> ne
/// traverse zéro que dans cette lecture-là. Les deux formats coexistent.
/// </para>
/// </remarks>
public sealed record Timbre(sbyte[] Donnees, int Fin, int LongueurBoucle, bool QuatreBits)
{
    /// <summary>Lit un bloc de timbre, ou rend <c>null</c> si ce n'en est pas un.</summary>
    public static Timbre? Lire(VmMemory memoire, int bloc)
    {
        if (memoire.ReadByte(bloc) != 0x02)
            return null;

        var longueur = memoire.ReadDWord(bloc + 2);
        var debutBoucle = memoire.ReadDWord(bloc + 8);
        var finBoucle = memoire.ReadDWord(bloc + 0x0C);

        // La lecture d'origine compte à rebours (IMG de la version 68000 :
        // `longsam1` décroît). En marche avant cela revient à jouer les
        // `longueur − 0x20` premiers octets, puis à reboucler sur les
        // `finBoucle − débutBoucle` derniers.
        // La longueur de l'en-tête compte des ÉCHANTILLONS, pas des octets.
        // C'est la structure du timbre 1 qui le montre : sur 12 234 échantillons
        // annoncés, la mesure trouve 12 230 quartets de son réel — puis, si l'on
        // lit deux fois plus loin, autant de zéros. Les quartets n'occupent donc
        // que la moitié en octets, et lire la longueur comme un compte d'octets
        // faisait jouer douze mille zéros : une valeur constante, tenue, soit
        // une composante continue à −0,94 de pleine échelle.
        var echantillons = longueur - 0x20;

        // [+6] distingue les deux formats — c'est le seul champ d'en-tête qui
        // varie d'un timbre à l'autre dans IBOISHAR, et il sépare exactement les
        // deux familles que la mesure isole.
        var quatreBits = memoire.ReadWord(bloc + 6) != 0;
        var octets = quatreBits ? (echantillons + 1) / 2 : echantillons;
        if (echantillons <= 0 || bloc + 0x10 + octets > memoire.Size)
            return null;

        // Les deux formats sont ramenés à la MÊME échelle, celle de huit bits
        // signés : un quartet vaut `n × 16 − 120`, ce qui centre 7 et 8 sur
        // ∓8 et couvre −120 à +120. Réduire au contraire les timbres huit bits
        // à seize niveaux leur ôtait leur résolution — et le timbre 7, seul de
        // sa famille, entre au sixième motif, là où le morceau devenait rêche.
        var donnees = new sbyte[echantillons];
        if (quatreBits)
        {
            for (var i = 0; i < octets; i++)
            {
                var o = memoire.ReadByte(bloc + 0x10 + i);
                if (i * 2 < echantillons)
                    donnees[i * 2] = (sbyte)((o >> 4) * 16 - 120);
                if (i * 2 + 1 < echantillons)
                    donnees[i * 2 + 1] = (sbyte)((o & 0x0F) * 16 - 120);
            }
        }
        else
        {
            for (var i = 0; i < echantillons; i++)
                donnees[i] = (sbyte)memoire.ReadByte(bloc + 0x10 + i);
        }

        var boucle = finBoucle - debutBoucle;
        return new Timbre(donnees, echantillons, boucle > 1 ? boucle : 0, quatreBits);
    }
}

/// <summary>Une voie du lecteur : un timbre, une hauteur, un volume.</summary>
public sealed class Voie
{
    public Timbre? Timbre;
    public double Position;
    public int Periode;
    public int Volume = 0x40;
    public bool Active;

    // Les trois champs que `soundvoix` retient de la case, et que `checkefft`
    // relit à chaque tic tant qu'une case non nulle ne les remplace pas.
    public int Valeur;                  // la période visée, pour le glissando
    public int Type;                    // l'octet 2 : quartet bas = commande
    public sbyte Delta;                 // le paramètre, SIGNÉ
}

/// <summary>
/// Le lecteur de musique d'ALIS, deuxième version — celui que <c>cmusic</c>
/// démarre sur un bloc de type <c>0x04</c>.
/// </summary>
/// <remarks>
/// <para>
/// C'est un <b>module de traqueur</b>, quatre voies, à la manière des modules
/// de l'Amiga. Contrairement à ce que « version AdLib » laisse croire, il n'y a
/// pas de synthèse FM : les timbres sont des échantillons, mixés en logiciel,
/// et la carte ne sert que de convertisseur. <c>START.EXE</c> le confirme à sa
/// façon — <c>IMG:0871A</c> ne bascule sur un autre chemin que si <b>trois</b>
/// timbres au moins sont de type 6, ce qui n'est pas le cas ici.
/// </para>
/// <para>La partition, à partir de <c>bloc + 6</c> :</para>
/// <code>
/// [0]        nombre de motifs
/// [1]        (ignoré)
/// [2..0x85]  la liste d'ordre, un octet par passage
/// [0x86..]   les motifs, 0x400 octets chacun
///            = 64 lignes de 0x10 octets = 4 voies de 4 octets
/// </code>
/// <para>Une case de voie, en <b>gros-boutiste</b> — les modules ont été
/// composés sur Atari et livrés tels quels, même en version PC :</para>
/// <code>
/// mot[0]   période (12 bits) ; le bit 12 est le bit haut du timbre
/// octet[2] quartet haut = timbre, quartet bas = commande
/// octet[3] paramètre de la commande
/// </code>
/// <para>
/// Le contrôle qui tranche : sur le premier motif, les 61 périodes non nulles
/// tombent toutes dans <c>1..0x357</c> lues en gros-boutiste, et aucune dans
/// l'autre sens.
/// </para>
/// </remarks>
public sealed class Musique
{
    /// <summary>Nombre de voies.</summary>
    public const int Voies = 4;

    /// <summary>Nombre de timbres adressables (<c>bx &amp; 0x1F</c>, <c>IMG:061E9</c>).</summary>
    public const int Timbres = 0x20;

    /// <summary>Lignes par motif.</summary>
    private const int Lignes = 0x40;

    /// <summary>Taille d'un motif, en octets.</summary>
    private const int TailleMotif = 0x400;

    /// <summary>Décalage des motifs depuis le début de la partition.</summary>
    private const int DebutMotifs = 0x86;

    /// <summary>
    /// Période la plus longue de la table (<c>tabfrq</c> en fait <c>0x358</c>).
    /// C'est aussi ce qui prouve la lecture gros-boutiste.
    /// </summary>
    private const int PeriodeMax = 0x357;

    /// <summary>Période la plus courte, bornée par <c>IMG</c> de <c>soundins</c>.</summary>
    private const int PeriodeMin = 0x71;

    private readonly Timbre?[] _timbres = new Timbre?[Timbres];
    private readonly Voie[] _voies = [new(), new(), new(), new()];

    private byte[] _partition = [];
    private int _nombreMotifs;
    private int _rang;                  // muptr — où on en est dans la liste d'ordre
    private int _ligne;                 // mucnt
    private int _attente;               // muspeed
    private int _lignesParTic;          // mutemp

    private int _tempo;                 // mutempo, l'opérande d'origine
    private int _volume;                // muvol
    private int _attaque, _duree, _chute, _bufA, _bufC;
    private int _volumeGeneral;         // muvolgen
    private bool _termine = true;

    private double _reste;              // accumulation vers le prochain tic à 50 Hz

    private readonly TextWriter? _journal =
        Environment.GetEnvironmentVariable("ISHAR_NOTES") is { Length: > 0 } f
            ? new StreamWriter(f) { AutoFlush = true }
            : null;

    /// <summary>Vrai tant qu'un morceau joue.</summary>
    public bool Joue => !_termine;

    /// <summary>
    /// <c>op_98 csetvolum</c> — le volume du morceau en cours.
    /// </summary>
    /// <remarks>
    /// <c>csetvolum</c> écrit dans <c>ss:[0xCDB]</c> (<c>IMG:060E5</c>), la
    /// case même que remplit le deuxième opérande de <c>cmusic</c> et que le
    /// pilote relit en <c>cl</c> : c'est donc bien le volume de la musique.
    /// L'autre case qu'il écrit, <c>ss:[0xDFE]</c>, est celle des bruitages.
    /// Aucun script de l'introduction ne s'en sert — la voie est portée mais
    /// n'a pas encore été exercée.
    /// </remarks>
    public void PoserVolume(int volume)
    {
        _volume = (volume >> 1) + 1;
        if (_attaque <= 0 && _chute > 0 && _duree == 0)
            return;                                       // en plein fondu : ne pas relever

        _volumeGeneral = _volume;
    }

    /// <summary>Diagnostic : où en est le lecteur.</summary>
    public string Etat => $"motif {_rang}/{_nombreMotifs}, ligne {_ligne}, "
        + $"vitesse {_lignesParTic}, volume {_volumeGeneral}/{_volume}, "
        + $"attaque {_attaque} duree {_duree} chute {_chute}, "
        + $"voies actives {_voies.Count(v => v.Active)}, "
        + $"{(_termine ? "ARRETE" : "en cours")}";

    /// <summary>
    /// Nombre d'échantillons de sortie entre deux tics du lecteur.
    /// </summary>
    /// <remarks>
    /// <c>mutaloop = 0x3E7 / (50000 / fréquence) + 1</c> : à 44 100 Hz cela fait
    /// 882 échantillons, soit exactement <b>50 Hz</b> — le retour de balayage de
    /// l'Atari. Le tempo de la musique ne suit donc <b>pas</b> le tic de la
    /// machine virtuelle, qui bat à 70,5 Hz et change avec <c>ctiming</c>.
    /// </remarks>
    public static double EchantillonsParTic =>
        0x3E7 / (50000.0 / Son.FrequenceSortie) + 1;

    /// <summary><c>op_CD cinstru</c> — range un timbre dans une case.</summary>
    public void PoserTimbre(int case_, Timbre? timbre)
    {
        // ISHAR_MUET=3,5,… remplace un timbre par du silence sans le retirer
        // de la table — le retirer laisserait la voie jouer le précédent. C'est
        // l'outil qui a isolé le timbre 3 comme source du bruit : muet, la part
        // d'énergie au-dessus de 6 kHz tombe ; seul, il la fait à lui tout seul.
        if (Environment.GetEnvironmentVariable("ISHAR_MUET") is { Length: > 0 } m
            && m.Split(',').Contains(case_.ToString()) && timbre is not null)
            timbre = timbre with { Donnees = new sbyte[timbre.Donnees.Length] };

        if (case_ is >= 0 and < Timbres)
            _timbres[case_ & 0x1F] = timbre;
    }

    /// <summary>
    /// <c>op_95 cmusic</c> sur un bloc de type <c>0x04</c> — démarre le morceau.
    /// </summary>
    /// <param name="partition">le contenu du bloc à partir de <c>+6</c></param>
    /// <param name="volume">opérande 2, <c>ss:[0xCDB]</c></param>
    /// <param name="tempo">opérande 3, <c>ss:[0xCD9]</c></param>
    /// <param name="attaque">opérande 4, <c>ss:[0xCE4]</c></param>
    /// <param name="duree">opérande 5, <c>ss:[0xCE8]</c></param>
    /// <param name="chute">opérande 6, <c>ss:[0xCE6]</c></param>
    public void Demarrer(byte[] partition, int volume, int tempo,
                         int attaque, int duree, int chute)
    {
        _partition = partition;
        if (partition.Length < 2)
            return;

        _nombreMotifs = partition[0];
        _volume = (volume >> 1) + 1;                       // audio.muvol
        _tempo = tempo;
        _lignesParTic = Math.Max(1, tempo * 6 / 0x20);     // audio.mutemp
        _attaque = attaque + 1;
        _duree = duree;
        _chute = chute + 1;
        _bufA = _attaque;
        _bufC = _chute;
        _volumeGeneral = _volume;

        _rang = 0;
        _ligne = 0;
        _attente = 1;
        _reste = 0;
        _termine = false;

        foreach (var v in _voies)
        {
            v.Timbre = null;
            v.Active = false;
            v.Volume = 0x40;
        }
    }

    /// <summary>
    /// <c>op_96 cdelmusic</c> — l'opérande est une <b>durée de fondu</b>, en
    /// tics de 50 Hz. À zéro seulement, la musique s'arrête net.
    /// </summary>
    /// <remarks>
    /// L'introduction s'en sert avec 50, soit une seconde : couper sec faisait
    /// disparaître le morceau d'un coup au lieu de l'éteindre.
    /// </remarks>
    public void Eteindre(int duree)
    {
        if (duree <= 0)
        {
            Arreter();
            return;
        }

        _volume = _volumeGeneral;                          // audio.muvol = muvolgen
        _chute = duree;
        _bufC = duree;
        _attaque = 0;
        _duree = 0;
    }

    /// <summary>Arrêt immédiat.</summary>
    public void Arreter()
    {
        _termine = true;
        foreach (var v in _voies)
            v.Active = false;
    }

    /// <summary>
    /// Mélange <paramref name="tampon"/> échantillons, en faisant battre le
    /// séquenceur au passage. Les valeurs rendues vont de −1 à +1.
    /// </summary>
    public void Melanger(Span<double> tampon)
    {
        if (_termine)
            return;

        for (var i = 0; i < tampon.Length; i++)
        {
            if (--_reste <= 0)
            {
                _reste += EchantillonsParTic;
                Tic();
                if (_termine)
                    return;
            }

            double v = 0;
            foreach (var voie in _voies)
                v += Echantillonner(voie);

            tampon[i] += v;
        }
    }

    /// <summary>Un tic du lecteur, à 50 Hz — l'enveloppe puis, s'il le faut, une ligne.</summary>
    private void Tic()
    {
        // L'enveloppe générale : attaque, tenue, chute (IMG de mv2_soundrout).
        if (_attaque > 0)
        {
            _attaque--;
            _volumeGeneral = _bufA == 0 ? _volume : _volume * _attaque / _bufA;
            _volumeGeneral = _volume - _volumeGeneral;
        }
        else if (_duree != 0)
        {
            // `muduree` est SIGNÉ : une valeur négative ne se décrémente jamais
            // (`if (muduree > 0) muduree--`), et le morceau tient indéfiniment.
            // C'est ainsi que la musique du titre ne s'arrête pas toute seule.
            if (_duree > 0)
                _duree--;

            _volumeGeneral = _volume;
        }
        else if (_chute > 0)
        {
            _chute--;
            _volumeGeneral = _bufC == 0 ? 0 : _volume * _chute / _bufC;
        }
        else
        {
            Arreter();
            return;
        }

        if (--_attente <= 0)
        {
            _attente = _lignesParTic;
            LireLigne();
        }

        // `mv2_checkefft` tourne à CHAQUE tic, pas seulement au changement de
        // ligne : c'est ce qui fait les glissandos et les fondus de volume.
        foreach (var voie in _voies)
            Effets(voie);
    }

    /// <summary><c>mv2_checkefft</c> — les quatre effets continus.</summary>
    private static void Effets(Voie voie)
    {
        int delta = voie.Delta;
        switch (voie.Type & 0x0F)
        {
            case 0x1:                                     // glisse vers l'aigu
                voie.Periode = Math.Max(PeriodeMin, voie.Periode - (delta & 0xFF));
                break;

            case 0x2:                                     // glisse vers le grave
                voie.Periode = Math.Min(PeriodeMax, voie.Periode + (delta & 0xFF));
                break;

            case 0x3:                                     // rejoint la note visée
            {
                var vise = Math.Clamp(voie.Valeur & 0x0FFF, PeriodeMin, PeriodeMax);
                var neuf = voie.Periode + delta;
                voie.Periode = delta < 0 ? Math.Max(neuf, vise) : Math.Min(neuf, vise);
                break;
            }

            case 0x5 or 0x6 or 0xA:                       // glissando de volume
            {
                var haut = (delta >> 4) & 0x0F;
                voie.Volume = haut == 0
                    ? Math.Max(0, voie.Volume - (delta & 0x0F))
                    : Math.Min(0x40, voie.Volume + haut);
                break;
            }
        }
    }

    /// <summary>Lit une ligne de motif et la donne aux quatre voies.</summary>
    private void LireLigne()
    {
        if (_ligne >= Lignes)
        {
            _ligne = 0;
            _rang++;
        }

        if (_rang >= _nombreMotifs)
            _rang = 0;

        var motif = _partition.Length > 2 + _rang ? _partition[2 + _rang] : 0;
        var adresse = DebutMotifs + motif * TailleMotif + _ligne * 0x10;
        if (adresse + 0x10 > _partition.Length)
        {
            Arreter();
            return;
        }

        for (var k = 0; k < Voies; k++)
        {
            // ISHAR_NOTES=<fichier> : le journal des évènements de notes.
            // C'est lui qui compare les deux séquenceurs sans passer par
            // l'audio — donc sans subir les écarts de ré-échantillonnage.
            var c = adresse + k * 4;
            _journal?.WriteLine($"{_rang} {_ligne} {k} " +
                                $"{(_partition[c] << 8) | _partition[c + 1]:x4} " +
                                $"{_partition[c + 2]:x2} {_partition[c + 3]:x2}");

            Declencher(_voies[k], c);
        }

        _ligne++;
    }

    /// <summary>Une case de voie : période, timbre, commande.</summary>
    private void Declencher(Voie voie, int o)
    {
        var periode = (_partition[o] << 8) | _partition[o + 1];   // gros-boutiste
        var octet2 = _partition[o + 2];
        var parametre = _partition[o + 3];

        // `soundvoix` ne retient les trois champs d'effet que si la case
        // entière est non nulle ; sinon l'effet en cours continue.
        if ((periode | octet2 | parametre) != 0)
        {
            voie.Valeur = periode;
            voie.Type = octet2;
            voie.Delta = (sbyte)parametre;
        }

        var commande = octet2 & 0x0F;

        if (periode != 0)
        {
            // Le numéro de timbre tient sur cinq bits : le quartet haut de
            // l'octet 2, moins un, plus seize si le bit 12 de la période est
            // mis. La chaîne d'origine (`>>1 ; -8 ; >>3`) déborde quand le
            // quartet vaut zéro — on borne plutôt que de reproduire le débord.
            var quartet = octet2 >> 4;
            var numero = quartet - 1 + ((periode & 0x1000) != 0 ? 16 : 0);
            periode &= 0x0FFF;
            periode = Math.Clamp(periode, PeriodeMin, PeriodeMax);

            // Commande 3 : glissando vers la note. La période visée est déjà
            // dans `Valeur` ; ni le timbre ni la lecture ne repartent
            // (`mv2_checkport`), sans quoi le glissando se transformerait en
            // suite de notes piquées.
            if (commande != 3)
            {
                if (numero is >= 0 and < Timbres && _timbres[numero] is { } timbre)
                {
                    voie.Timbre = timbre;
                    voie.Position = 0;
                    voie.Volume = 0x40;
                    voie.Active = true;
                }

                voie.Periode = periode;
            }
        }

        // mv2_checkcom : les commandes qui portent sur la structure et le
        // volume — celles-ci n'agissent qu'à la lecture de la ligne.
        switch (commande)
        {
            case 0x0B:                                    // saut de motif
                _rang = parametre - 1;
                _ligne = Lignes;
                break;
            case 0x0C:                                    // volume de la voie
                voie.Volume = parametre > 0x40 ? 0 : parametre;
                break;
            case 0x0D:                                    // fin de motif
                _ligne = Lignes;
                break;
            case 0x0F:                                    // vitesse
                // `mutempo`, l'opérande d'origine, sert de base — pas la
                // vitesse courante. Partir de la valeur courante la divise à
                // chaque changement, et le morceau s'emballe.
                _lignesParTic = Math.Max(1, _tempo * (parametre & 0x1F) / 0x20);
                _attente = _lignesParTic;
                break;
        }
    }

    /// <summary>
    /// Avancement dans le timbre, par échantillon de sortie.
    /// </summary>
    /// <remarks>
    /// <c>frqmod = (50000 / fréquence) × 0x48D378</c> et <c>pas = frqmod /
    /// période / 65536</c>. Le constante <c>0x48D378</c> vaut 4 772 728, soit
    /// exactement quatre fois l'horloge du PIT — la fréquence rendue est donc
    /// <c>3 641 190 / période</c> hertz.
    /// </remarks>
    private static double PasPour(int periode) =>
        50000.0 / Son.FrequenceSortie * 0x48D378 / periode / 65536.0;

    /// <summary>Un échantillon d'une voie, entre −1 et +1, volume compris.</summary>
    private double Echantillonner(Voie voie)
    {
        if (!voie.Active || voie.Timbre is not { } t)
            return 0;

        var index = (int)voie.Position;
        if (index >= t.Fin)
        {
            if (t.LongueurBoucle <= 0)
            {
                voie.Active = false;
                return 0;
            }

            voie.Position -= t.LongueurBoucle;
            index = (int)voie.Position;
            if (index < 0 || index >= t.Fin)
            {
                voie.Active = false;
                return 0;
            }
        }

        voie.Position += PasPour(voie.Periode);

        // `f_volume` : ((volsam × muvolgen) >> 6) − 1, jamais négatif. Le tout
        // ramené entre −1 et +1, et divisé par le nombre de voies.
        var gain = Math.Max(0, (voie.Volume * _volumeGeneral >> 6) - 1) / 63.0;
        return t.Donnees[index] / 128.0 * gain / Voies;
    }
}

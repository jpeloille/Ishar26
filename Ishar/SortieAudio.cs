using Ishar.Vm;
using SDL3;

namespace Ishar;

/// <summary>
/// La carte son de l'hôte : elle tire les échantillons de <see cref="Son"/> et
/// les pousse au périphérique.
/// </summary>
/// <remarks>
/// <para>
/// On alimente le flux depuis la boucle d'affichage plutôt que par un rappel :
/// la machine virtuelle et le rendu sonore restent alors sur le même fil, dans
/// le même ordre qu'à l'origine, où c'est l'interruption du timer qui poussait
/// les octets. On garde une avance d'environ deux images.
/// </para>
/// <para>
/// Un défaut d'ouverture n'est pas fatal : sans carte, la partie se joue muette.
/// </para>
/// </remarks>
public sealed class SortieAudio : IDisposable
{
    private const int Avance = Son.FrequenceSortie / 20;   // ~50 ms de réserve

    private readonly Son _son;
    private IntPtr _flux;
    private short[] _tampon = [];
    private byte[] _octets = [];

    public SortieAudio(Son son) => _son = son;

    /// <summary>Vrai si le périphérique est ouvert.</summary>
    public bool Ouvert => _flux != IntPtr.Zero;

    /// <summary>Ouvre le périphérique. Rend faux sans faire d'histoire s'il n'y en a pas.</summary>
    public bool Ouvrir()
    {
        if (!SDL.InitSubSystem(SDL.InitFlags.Audio))
            return false;

        var voulu = new SDL.AudioSpec
        {
            Format = SDL.AudioFormat.AudioS16LE,
            Channels = 1,
            Freq = Son.FrequenceSortie,
        };

        _flux = SDL.OpenAudioDeviceStream(SDL.AudioDeviceDefaultPlayback, in voulu, null, IntPtr.Zero);
        if (_flux == IntPtr.Zero)
        {
            Console.Error.WriteLine($"son : pas de peripherique ({SDL.GetError()}) — partie muette");
            return false;
        }

        SDL.ResumeAudioStreamDevice(_flux);
        return true;
    }

    /// <summary>
    /// Complète la réserve du périphérique. À appeler une fois par image.
    /// </summary>
    public void Alimenter()
    {
        if (_flux == IntPtr.Zero)
            return;

        var enAttente = SDL.GetAudioStreamQueued(_flux) / sizeof(short);
        var manquants = Avance - enAttente;
        if (manquants <= 0)
            return;

        if (_tampon.Length < manquants)
        {
            _tampon = new short[manquants];
            _octets = new byte[manquants * sizeof(short)];
        }

        var tranche = _tampon.AsSpan(0, manquants);
        _son.Restituer(tranche);
        Buffer.BlockCopy(_tampon, 0, _octets, 0, manquants * sizeof(short));

        unsafe
        {
            fixed (byte* p = _octets)
                SDL.PutAudioStreamData(_flux, (IntPtr)p, manquants * sizeof(short));
        }
    }

    public void Dispose()
    {
        if (_flux == IntPtr.Zero)
            return;

        SDL.DestroyAudioStream(_flux);
        _flux = IntPtr.Zero;
    }
}

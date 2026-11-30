using Windows.Foundation.Collections;
using Windows.Media.Core;
using Windows.Media.Playback;

// İki konuşma kütüphanesinde aynı adlı sınıflar (SpeechSynthesizer vb.) olduğu için takma adlar kullanılır
using Sapi = System.Speech.Synthesis;
using WinSpeech = Windows.Media.SpeechSynthesis;

namespace SpeechApp.Services;

/// <summary>Metin okuma (TTS) bölümünün durumu.</summary>
public enum TtsState
{
    Idle,       // Beklemede
    Speaking,   // Okuyor
    Paused      // Duraklatıldı
}

/// <summary>Okunan kelimenin metin içindeki konumu (vurgulamak için).</summary>
public class WordSpokenEventArgs : EventArgs
{
    public WordSpokenEventArgs(int position, int length)
    {
        Position = position;
        Length = length;
    }

    public int Position { get; }
    public int Length { get; }
}

/// <summary>Bir metin okuma sesi. Hangi motora ait olduğunu da bilir.</summary>
public class TtsVoice
{
    public TtsVoice(string id, string displayName, string culture, string gender, ITextToSpeechService engine)
    {
        Id = id;
        DisplayName = displayName;
        Culture = culture ?? string.Empty;
        Gender = gender;
        Engine = engine;
    }

    public string Id { get; }
    public string DisplayName { get; }

    /// <summary>Dil kodu, ör. "tr-TR", "en-US".</summary>
    public string Culture { get; }

    public string Gender { get; }
    public ITextToSpeechService Engine { get; }

    public bool IsTurkish => Culture.StartsWith("tr", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{DisplayName} ({Culture}) - {Engine.EngineName}";
}

/// <summary>
/// Metin okuma motorlarının ortak arayüzü.
/// Form, hangi motorun (SAPI veya Windows OneCore) kullanıldığını bilmeden bu arayüz üzerinden çalışır.
/// </summary>
public interface ITextToSpeechService : IDisposable
{
    /// <summary>Arayüzde gösterilecek motor adı.</summary>
    string EngineName { get; }

    TtsState State { get; }

    event EventHandler StateChanged;
    event EventHandler<WordSpokenEventArgs> WordSpoken;

    List<TtsVoice> GetVoices();
    void SelectVoice(TtsVoice voice);

    /// <summary>Konuşma hızı: -10 (yavaş) ile 10 (hızlı) arası.</summary>
    int Rate { get; set; }

    /// <summary>Ses seviyesi: 0 - 100.</summary>
    int Volume { get; set; }

    Task SpeakAsync(string text);
    void Pause();
    void Resume();
    void Stop();
}

/// <summary>
/// Klasik Windows masaüstü sesleri (SAPI) için System.Speech SpeechSynthesizer sarmalayıcısı.
/// Başlat / Duraklat / Devam / Durdur işlemlerini ve durum takibini tek yerde toplar.
/// </summary>
public sealed class SapiTextToSpeechService : ITextToSpeechService
{
    private readonly Sapi.SpeechSynthesizer _synth;
    private Sapi.Prompt _currentPrompt;

    public string EngineName => "SAPI";

    public TtsState State { get; private set; } = TtsState.Idle;

    public event EventHandler StateChanged;

    /// <summary>Okunan kelimenin metin içindeki konumu (vurgulamak için).</summary>
    public event EventHandler<WordSpokenEventArgs> WordSpoken;

    public SapiTextToSpeechService()
    {
        _synth = new Sapi.SpeechSynthesizer();
        _synth.SetOutputToDefaultAudioDevice();
        _synth.SpeakProgress += (s, e) =>
            WordSpoken?.Invoke(this, new WordSpokenEventArgs(e.CharacterPosition, e.CharacterCount));
        _synth.SpeakCompleted += Synth_SpeakCompleted;
    }

    /// <summary>Bilgisayarda yüklü ve etkin sesler.</summary>
    public List<TtsVoice> GetVoices() =>
        _synth.GetInstalledVoices()
            .Where(v => v.Enabled)
            .Select(v => new TtsVoice(v.VoiceInfo.Name, v.VoiceInfo.Name, v.VoiceInfo.Culture?.Name,
                                      v.VoiceInfo.Gender.ToString(), this))
            .ToList();

    public void SelectVoice(TtsVoice voice)
    {
        _synth.SelectVoice(voice.Id);
    }

    /// <summary>Konuşma hızı: -10 (yavaş) ile 10 (hızlı) arası.</summary>
    public int Rate
    {
        get => _synth.Rate;
        set => _synth.Rate = Math.Clamp(value, -10, 10);
    }

    /// <summary>Ses seviyesi: 0 - 100.</summary>
    public int Volume
    {
        get => _synth.Volume;
        set => _synth.Volume = Math.Clamp(value, 0, 100);
    }

    public Task SpeakAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Okunacak metin boş olamaz.", nameof(text));

        Stop();
        _currentPrompt = _synth.SpeakAsync(text); // Asenkron: arayüz donmaz
        SetState(TtsState.Speaking);
        return Task.CompletedTask;
    }

    public void Pause()
    {
        if (State != TtsState.Speaking) return;
        _synth.Pause();
        SetState(TtsState.Paused);
    }

    public void Resume()
    {
        if (State != TtsState.Paused) return;
        _synth.Resume();
        SetState(TtsState.Speaking);
    }

    public void Stop()
    {
        if (State == TtsState.Idle) return;

        // Duraklatılmış sentezleyici iptal edilmeden önce devam ettirilmelidir
        if (State == TtsState.Paused)
            _synth.Resume();

        _currentPrompt = null;
        _synth.SpeakAsyncCancelAll();
        SetState(TtsState.Idle);
    }

    private void Synth_SpeakCompleted(object sender, Sapi.SpeakCompletedEventArgs e)
    {
        // İptal edilen eski bir okuma bittiğinde yeni okumanın durumunu bozmamak için kontrol
        if (_currentPrompt != null && e.Prompt == _currentPrompt)
        {
            _currentPrompt = null;
            SetState(TtsState.Idle);
        }
    }

    private void SetState(TtsState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        try
        {
            if (State == TtsState.Paused) _synth.Resume();
            _synth.SpeakAsyncCancelAll();
        }
        catch (InvalidOperationException) { }
        _synth.Dispose();
    }
}

/// <summary>
/// Windows 10/11'in yeni konuşma altyapısını (Windows.Media.SpeechSynthesis / OneCore) kullanan metin okuma servisi.
/// Türkçe ses (ör. "Microsoft Tolga") bu altyapıda bulunur; System.Speech (SAPI) bu sesleri göremez.
/// Metin önce ses akışına dönüştürülür, sonra MediaPlayer ile çalınır (bu sayede duraklatma/devam mümkündür).
/// </summary>
public sealed class WindowsTextToSpeechService : ITextToSpeechService
{
    private readonly WinSpeech.SpeechSynthesizer _synth;
    private readonly MediaPlayer _player;
    private readonly SynchronizationContext _uiContext;

    private int _rate;
    private int _volume = 100;

    // Her yeni okumada artar; durdurulmuş eski okumalardan gelen olayları ayırt etmeye yarar
    private int _playbackId;

    public WindowsTextToSpeechService()
    {
        // Form tarafından UI iş parçacığında oluşturulur; olayları bu iş parçacığına taşımak için saklanır
        _uiContext = SynchronizationContext.Current;

        _synth = new WinSpeech.SpeechSynthesizer();
        _synth.Options.IncludeWordBoundaryMetadata = true; // Kelime vurgusu için

        _player = new MediaPlayer { AutoPlay = false };
        _player.MediaEnded += (sender, args) => PostToUi(() =>
        {
            if (State != TtsState.Idle)
                SetState(TtsState.Idle);
        });
        _player.MediaFailed += (sender, args) => PostToUi(() =>
        {
            SetState(TtsState.Idle);
            PlaybackFailed?.Invoke(this, "Ses çalınamadı: " + args.ErrorMessage);
        });
    }

    public string EngineName => "Windows";

    public TtsState State { get; private set; } = TtsState.Idle;

    public event EventHandler StateChanged;
    public event EventHandler<WordSpokenEventArgs> WordSpoken;

    /// <summary>Çalma sırasında oluşan hata (arayüzde gösterilmek üzere).</summary>
    public event EventHandler<string> PlaybackFailed;

    /// <summary>Bu bilgisayarda Windows konuşma altyapısı ve en az bir ses var mı?</summary>
    public static bool IsAvailable()
    {
        try
        {
            return WinSpeech.SpeechSynthesizer.AllVoices.Count > 0;
        }
        catch (Exception)
        {
            // Eski Windows sürümü veya bileşen eksik
            return false;
        }
    }

    public List<TtsVoice> GetVoices() =>
        WinSpeech.SpeechSynthesizer.AllVoices
            .Select(v => new TtsVoice(v.Id, v.DisplayName, v.Language, v.Gender.ToString(), this))
            .ToList();

    public void SelectVoice(TtsVoice voice)
    {
        WinSpeech.VoiceInformation info = WinSpeech.SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Id == voice.Id);
        if (info == null)
            throw new ArgumentException("Seçilen ses bulunamadı: " + voice.DisplayName);

        Stop();
        _synth.Voice = info;
    }

    public int Rate
    {
        get => _rate;
        set => _rate = Math.Clamp(value, -10, 10);
    }

    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            _player.Volume = _volume / 100.0;
        }
    }

    public async Task SpeakAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Okunacak metin boş olamaz.", nameof(text));

        Stop();
        int id = ++_playbackId;
        SetState(TtsState.Speaking);

        WinSpeech.SpeechSynthesisStream stream;
        try
        {
            _synth.Options.SpeakingRate = ToSpeakingRate(_rate);
            stream = await _synth.SynthesizeTextToStreamAsync(text);
        }
        catch (Exception)
        {
            SetState(TtsState.Idle);
            throw;
        }

        // Ses hazırlanırken kullanıcı Durdur'a bastıysa bu okumayı iptal et
        if (id != _playbackId)
        {
            stream.Dispose();
            return;
        }

        MediaSource source = MediaSource.CreateFromStream(stream, stream.ContentType);
        var item = new MediaPlaybackItem(source);
        RegisterWordBoundaryEvents(item, id);

        _player.Source = item;
        _player.Volume = _volume / 100.0;
        _player.Play();
    }

    public void Pause()
    {
        if (State != TtsState.Speaking) return;
        _player.Pause();
        SetState(TtsState.Paused);
    }

    public void Resume()
    {
        if (State != TtsState.Paused) return;
        _player.Play();
        SetState(TtsState.Speaking);
    }

    public void Stop()
    {
        _playbackId++;
        if (State == TtsState.Idle) return;

        _player.Pause();
        _player.Source = null;
        SetState(TtsState.Idle);
    }

    /// <summary>
    /// Sentezlenen ses akışı, her kelime için bir "SpeechWord" zaman işareti (cue) içerir.
    /// Kelime sırası geldiğinde CueEntered olayı tetiklenir ve kelimenin metindeki konumu verilir.
    /// </summary>
    private void RegisterWordBoundaryEvents(MediaPlaybackItem item, int id)
    {
        for (int i = 0; i < item.TimedMetadataTracks.Count; i++)
            RegisterWordTrack(item, i, id);

        item.TimedMetadataTracksChanged += (sender, args) =>
        {
            if (args.CollectionChange == CollectionChange.ItemInserted)
                RegisterWordTrack(sender, (int)args.Index, id);
        };
    }

    private void RegisterWordTrack(MediaPlaybackItem item, int index, int id)
    {
        TimedMetadataTrack track = item.TimedMetadataTracks[index];
        if (track.Id != "SpeechWord")
            return;

        track.CueEntered += (sender, args) =>
        {
            if (id != _playbackId || !(args.Cue is SpeechCue cue))
                return;
            if (cue.StartPositionInInput == null || cue.EndPositionInInput == null)
                return;

            int start = cue.StartPositionInInput.Value;
            int length = cue.EndPositionInInput.Value - start + 1;
            PostToUi(() => WordSpoken?.Invoke(this, new WordSpokenEventArgs(start, length)));
        };

        // Uygulama cue olaylarını kendisi işleyecek
        item.TimedMetadataTracks.SetPresentationMode((uint)index, TimedMetadataTrackPresentationMode.ApplicationPresented);
    }

    /// <summary>
    /// SAPI hız ölçeğini (-10..10) Windows ölçeğine (0.5..3.0, normal = 1.0) çevirir.
    /// </summary>
    private static double ToSpeakingRate(int rate) =>
        rate >= 0 ? 1.0 + rate * 0.2 : 1.0 + rate * 0.05;

    private void SetState(TtsState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>MediaPlayer olayları arka plan iş parçacığından gelir; UI iş parçacığına taşınır.</summary>
    private void PostToUi(Action action)
    {
        if (_uiContext != null)
            _uiContext.Post(_ => action(), null);
        else
            action();
    }

    public void Dispose()
    {
        _playbackId++;
        _player.Dispose();
        _synth.Dispose();
    }
}

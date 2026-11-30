using System.IO.Compression;
using System.Text.Json;
using NAudio.Wave;
// İki konuşma kütüphanesinde aynı adlı sınıflar (SpeechRecognizer vb.) olduğu için takma adlar kullanılır
using Sapi = System.Speech.Recognition;
using WinSR = Windows.Media.SpeechRecognition;

namespace SpeechApp.Services;

/// <summary>Tanınan bir konuşma sonucu.</summary>
public class SpeechResult
{
    public SpeechResult(string text, float confidence)
    {
        Text = text;
        Confidence = confidence;
        Timestamp = DateTime.Now;
    }

    public string Text { get; }
    public float Confidence { get; }
    public DateTime Timestamp { get; }

    public override string ToString() => $"[{Timestamp:HH:mm:ss}] (%{Confidence * 100:0}) {Text}";
}

/// <summary>Mikrofon / konuşma tanıma servisi kullanılamadığında fırlatılır (kullanıcıya gösterilecek mesajı taşır).</summary>
public class SpeechServiceException : Exception
{
    public SpeechServiceException(string message, Exception inner = null) : base(message, inner) { }
}

/// <summary>Tanıma dili seçeneği. Hangi motora ait olduğunu da bilir.</summary>
public class RecognitionLanguage
{
    public RecognitionLanguage(string tag, string displayName, ISpeechToTextEngine engine, object engineData)
    {
        Tag = tag ?? string.Empty;
        DisplayName = displayName;
        Engine = engine;
        EngineData = engineData;
    }

    /// <summary>Dil kodu, ör. "tr-TR", "en-US".</summary>
    public string Tag { get; }
    public string DisplayName { get; }
    public ISpeechToTextEngine Engine { get; }

    /// <summary>Motora özel bilgi (SAPI için RecognizerInfo, Windows için Language).</summary>
    public object EngineData { get; }

    public bool IsTurkish => Tag.StartsWith("tr", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Tag} - {DisplayName} ({Engine.EngineName})";
}

/// <summary>Konuşma tanıma motorlarının ortak arayüzü.</summary>
public interface ISpeechToTextEngine : IDisposable
{
    string EngineName { get; }
    bool IsListening { get; }

    event EventHandler<SpeechResult> Recognized;
    event EventHandler<string> Hypothesized;
    event EventHandler<int> AudioLevelChanged;
    event EventHandler<string> ErrorOccurred;
    event EventHandler ListeningChanged;

    /// <summary>Kullanıcıya gösterilecek ara durum mesajı (ör. "Model indiriliyor %40").</summary>
    event EventHandler<string> StatusMessage;

    List<RecognitionLanguage> GetLanguages();
    Task StartAsync(RecognitionLanguage language);
    Task StopAsync();
}

/// <summary>
/// Form'un kullandığı konuşma tanıma servisi.
/// Klasik SAPI tanıyıcısını ve Windows 10/11'in yeni tanıma altyapısını birlikte yönetir;
/// seçilen dile göre doğru motoru çalıştırır ve olaylarını forma iletir.
/// </summary>
public sealed class SpeechToTextService : IDisposable
{
    private readonly List<ISpeechToTextEngine> _engines = new List<ISpeechToTextEngine>();
    private readonly VoskSpeechToTextEngine _vosk = new VoskSpeechToTextEngine();
    private ISpeechToTextEngine _active;

    public SpeechToTextService()
    {
        // Vosk her bilgisayarda çalışır (Windows konuşma bileşenlerine ihtiyaç duymaz); Türkçe modeli vardır
        AddEngine(_vosk);
        AddEngine(new SapiSpeechToTextEngine());
        if (WindowsSpeechToTextEngine.IsAvailable())
            AddEngine(new WindowsSpeechToTextEngine());
    }

    public bool IsListening => _active != null && _active.IsListening;

    /// <summary>Mikrofon seçimi (Vosk motoru için): -1 = Windows varsayılanı.</summary>
    public int MicrophoneDeviceNumber
    {
        get => _vosk.DeviceNumber;
        set => _vosk.DeviceNumber = value;
    }

    public static List<string> GetMicrophoneNames() => VoskSpeechToTextEngine.GetMicrophoneNames();

    public event EventHandler<SpeechResult> Recognized;
    public event EventHandler<string> Hypothesized;
    public event EventHandler<int> AudioLevelChanged;
    public event EventHandler<string> ErrorOccurred;
    public event EventHandler ListeningChanged;
    public event EventHandler<string> StatusMessage;

    /// <summary>Tüm motorlardaki kullanılabilir tanıma dilleri.</summary>
    public List<RecognitionLanguage> GetLanguages()
    {
        var result = new List<RecognitionLanguage>();
        foreach (ISpeechToTextEngine engine in _engines)
        {
            try
            {
                result.AddRange(engine.GetLanguages());
            }
            catch (Exception)
            {
                // Bir motor dil listesini veremezse diğerleriyle devam edilir
            }
        }
        return result;
    }

    public async Task StartAsync(RecognitionLanguage language)
    {
        if (IsListening) return;
        if (language == null)
            throw new SpeechServiceException("Bilgisayarda kullanılabilir bir konuşma tanıma dili bulunamadı.");

        _active = language.Engine;
        await _active.StartAsync(language);
    }

    public async Task StopAsync()
    {
        if (_active != null)
            await _active.StopAsync();
    }

    private void AddEngine(ISpeechToTextEngine engine)
    {
        // Yalnızca aktif motorun olayları forma iletilir
        engine.Recognized += (s, e) => { if (s == _active) Recognized?.Invoke(this, e); };
        engine.Hypothesized += (s, e) => { if (s == _active) Hypothesized?.Invoke(this, e); };
        engine.AudioLevelChanged += (s, e) => { if (s == _active) AudioLevelChanged?.Invoke(this, e); };
        engine.ErrorOccurred += (s, e) => { if (s == _active) ErrorOccurred?.Invoke(this, e); };
        engine.ListeningChanged += (s, e) => { if (s == _active) ListeningChanged?.Invoke(this, e); };
        engine.StatusMessage += (s, e) => { if (s == _active) StatusMessage?.Invoke(this, e); };
        _engines.Add(engine);
    }

    public void Dispose()
    {
        foreach (ISpeechToTextEngine engine in _engines)
            engine.Dispose();
    }
}

/// <summary>
/// Klasik Windows masaüstü konuşma tanıma (SAPI / System.Speech) ile sürekli dikte.
/// Not: Türkçe Windows'larda bu tanıyıcı genellikle yüklü değildir.
/// </summary>
public sealed class SapiSpeechToTextEngine : ISpeechToTextEngine
{
    private Sapi.SpeechRecognitionEngine _engine;

    public string EngineName => "SAPI";
    public bool IsListening { get; private set; }

    /// <summary>Bu güven skorunun altındaki sonuçlar yok sayılır (0 - 1).</summary>
    public float MinimumConfidence { get; set; } = 0.2f;

    public event EventHandler<SpeechResult> Recognized;
    public event EventHandler<string> Hypothesized;
    public event EventHandler<int> AudioLevelChanged;
    public event EventHandler<string> ErrorOccurred;
    public event EventHandler ListeningChanged;
#pragma warning disable CS0067 // Bu motor ara durum mesajı üretmez
    public event EventHandler<string> StatusMessage;
#pragma warning restore CS0067

    public List<RecognitionLanguage> GetLanguages()
    {
        try
        {
            return Sapi.SpeechRecognitionEngine.InstalledRecognizers()
                .Select(info => new RecognitionLanguage(info.Culture.Name, info.Culture.NativeName, this, info))
                .ToList();
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is PlatformNotSupportedException)
        {
            return new List<RecognitionLanguage>();
        }
    }

    public Task StartAsync(RecognitionLanguage language)
    {
        if (IsListening) return Task.CompletedTask;

        var recognizer = (Sapi.RecognizerInfo)language.EngineData;
        try
        {
            _engine = new Sapi.SpeechRecognitionEngine(recognizer);
            _engine.SetInputToDefaultAudioDevice();
            _engine.LoadGrammar(new Sapi.DictationGrammar());

            _engine.SpeechRecognized += Engine_SpeechRecognized;
            _engine.SpeechHypothesized += Engine_SpeechHypothesized;
            _engine.AudioLevelUpdated += Engine_AudioLevelUpdated;
            _engine.RecognizeCompleted += Engine_RecognizeCompleted;

            _engine.RecognizeAsync(Sapi.RecognizeMode.Multiple); // Durdurulana kadar dinle
        }
        catch (InvalidOperationException ex)
        {
            DisposeEngine();
            throw new SpeechServiceException(
                "Mikrofona erişilemedi. Mikrofonun takılı olduğundan ve Windows gizlilik ayarlarında " +
                "masaüstü uygulamalarının mikrofona erişimine izin verildiğinden emin olun.", ex);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is PlatformNotSupportedException ||
                                   ex is UnauthorizedAccessException || ex is FormatException)
        {
            DisposeEngine();
            throw new SpeechServiceException($"Konuşma tanıma servisi başlatılamadı ({language.Tag}): {ex.Message}", ex);
        }

        IsListening = true;
        ListeningChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        if (!IsListening) return Task.CompletedTask;

        DisposeEngine();
        IsListening = false;
        AudioLevelChanged?.Invoke(this, 0);
        ListeningChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    private void Engine_SpeechRecognized(object sender, Sapi.SpeechRecognizedEventArgs e)
    {
        if (e.Result == null || e.Result.Confidence < MinimumConfidence)
            return;

        Recognized?.Invoke(this, new SpeechResult(e.Result.Text, e.Result.Confidence));
    }

    private void Engine_SpeechHypothesized(object sender, Sapi.SpeechHypothesizedEventArgs e)
    {
        Hypothesized?.Invoke(this, e.Result?.Text ?? string.Empty);
    }

    private void Engine_AudioLevelUpdated(object sender, Sapi.AudioLevelUpdatedEventArgs e)
    {
        AudioLevelChanged?.Invoke(this, e.AudioLevel);
    }

    private void Engine_RecognizeCompleted(object sender, Sapi.RecognizeCompletedEventArgs e)
    {
        // Motoru kendi olay işleyicisi içinde kapatmak yerine formun durdurması beklenir
        if (e.Error != null)
            ErrorOccurred?.Invoke(this, "Konuşma tanıma hatası: " + e.Error.Message);
    }

    private void DisposeEngine()
    {
        if (_engine == null) return;

        Sapi.SpeechRecognitionEngine engine = _engine;
        _engine = null;

        engine.SpeechRecognized -= Engine_SpeechRecognized;
        engine.SpeechHypothesized -= Engine_SpeechHypothesized;
        engine.AudioLevelUpdated -= Engine_AudioLevelUpdated;
        engine.RecognizeCompleted -= Engine_RecognizeCompleted;

        try
        {
            engine.RecognizeAsyncCancel();
        }
        catch (InvalidOperationException) { }
        engine.Dispose();
    }

    public void Dispose() => DisposeEngine();
}

/// <summary>
/// Windows 10/11'in yeni konuşma tanıma altyapısı (Windows.Media.SpeechRecognition) ile sürekli dikte.
/// Ayarlar'dan eklenen dil paketlerinin konuşma tanıma bileşeni bu altyapıya yüklenir.
/// Serbest dikte için Windows'ta "Çevrimiçi konuşma tanıma" ayarının açık olması gerekir.
/// </summary>
public sealed class WindowsSpeechToTextEngine : ISpeechToTextEngine
{
    // Windows'un bilinen hata kodları
    private const int PrivacyPolicyNotAccepted = unchecked((int)0x80045509);
    private const int AccessDenied = unchecked((int)0x80070005);

    private readonly SynchronizationContext _uiContext;
    private WinSR.SpeechRecognizer _recognizer;
    private bool _stopping;

    public WindowsSpeechToTextEngine()
    {
        _uiContext = SynchronizationContext.Current;
    }

    public string EngineName => "Windows";
    public bool IsListening { get; private set; }

    public event EventHandler<SpeechResult> Recognized;
    public event EventHandler<string> Hypothesized;
    public event EventHandler<int> AudioLevelChanged;
    public event EventHandler<string> ErrorOccurred;
    public event EventHandler ListeningChanged;
#pragma warning disable CS0067 // Bu motor ara durum mesajı üretmez
    public event EventHandler<string> StatusMessage;
#pragma warning restore CS0067

    public static bool IsAvailable()
    {
        try
        {
            return WinSR.SpeechRecognizer.SupportedTopicLanguages.Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public List<RecognitionLanguage> GetLanguages() =>
        WinSR.SpeechRecognizer.SupportedTopicLanguages
            .Select(lang => new RecognitionLanguage(lang.LanguageTag, lang.NativeName, this, lang))
            .ToList();

    public async Task StartAsync(RecognitionLanguage language)
    {
        if (IsListening) return;

        var lang = (Windows.Globalization.Language)language.EngineData;
        try
        {
            _recognizer = new WinSR.SpeechRecognizer(lang);

            // Serbest konuşma (dikte) kısıtı
            _recognizer.Constraints.Add(
                new WinSR.SpeechRecognitionTopicConstraint(WinSR.SpeechRecognitionScenario.Dictation, "dikte"));

            WinSR.SpeechRecognitionCompilationResult compilation = await _recognizer.CompileConstraintsAsync();
            if (compilation.Status != WinSR.SpeechRecognitionResultStatus.Success)
                throw new SpeechServiceException(
                    $"Konuşma tanıma hazırlanamadı ({language.Tag}): {DescribeStatus(compilation.Status)}");

            // Sessizlikte oturumun hemen kapanmaması için süreyi uzat
            _recognizer.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromMinutes(2);

            _recognizer.HypothesisGenerated += Recognizer_HypothesisGenerated;
            _recognizer.ContinuousRecognitionSession.ResultGenerated += Session_ResultGenerated;
            _recognizer.ContinuousRecognitionSession.Completed += Session_Completed;

            _stopping = false;
            await _recognizer.ContinuousRecognitionSession.StartAsync();
        }
        catch (SpeechServiceException)
        {
            DisposeRecognizer();
            throw;
        }
        catch (Exception ex) when (ex.HResult == PrivacyPolicyNotAccepted)
        {
            DisposeRecognizer();
            throw new SpeechServiceException(
                "Windows'ta çevrimiçi konuşma tanıma kapalı.\n\n" +
                "Ayarlar > Gizlilik ve güvenlik > Konuşma bölümünden \"Çevrimiçi konuşma tanıma\" seçeneğini açıp tekrar deneyin.", ex);
        }
        catch (Exception ex) when (ex.HResult == AccessDenied || ex is UnauthorizedAccessException)
        {
            DisposeRecognizer();
            throw new SpeechServiceException(
                "Mikrofona erişim izni yok.\n\n" +
                "Ayarlar > Gizlilik ve güvenlik > Mikrofon bölümünden masaüstü uygulamalarının mikrofona erişimine izin verin.", ex);
        }
        catch (Exception ex)
        {
            DisposeRecognizer();
            throw new SpeechServiceException($"Konuşma tanıma başlatılamadı ({language.Tag}): {ex.Message}", ex);
        }

        IsListening = true;
        AudioLevelChanged?.Invoke(this, 50); // Bu API ses seviyesi vermez; dinlendiğini göstermek için sabit değer
        ListeningChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task StopAsync()
    {
        if (!IsListening) return;

        _stopping = true;
        try
        {
            await _recognizer.ContinuousRecognitionSession.StopAsync();
        }
        catch (Exception)
        {
            // Oturum zaten kapanmış olabilir
        }
        FinishListening();
    }

    private void Recognizer_HypothesisGenerated(WinSR.SpeechRecognizer sender, WinSR.SpeechRecognitionHypothesisGeneratedEventArgs args)
    {
        string text = args.Hypothesis?.Text ?? string.Empty;
        PostToUi(() => Hypothesized?.Invoke(this, text));
    }

    private void Session_ResultGenerated(WinSR.SpeechContinuousRecognitionSession sender,
                                         WinSR.SpeechContinuousRecognitionResultGeneratedEventArgs args)
    {
        WinSR.SpeechRecognitionResult result = args.Result;
        if (result.Status != WinSR.SpeechRecognitionResultStatus.Success ||
            result.Confidence == WinSR.SpeechRecognitionConfidence.Rejected ||
            string.IsNullOrWhiteSpace(result.Text))
        {
            return;
        }

        var speechResult = new SpeechResult(result.Text, (float)result.RawConfidence);
        PostToUi(() => Recognized?.Invoke(this, speechResult));
    }

    private void Session_Completed(WinSR.SpeechContinuousRecognitionSession sender,
                                   WinSR.SpeechContinuousRecognitionCompletedEventArgs args)
    {
        WinSR.SpeechRecognitionResultStatus status = args.Status;
        PostToUi(() =>
        {
            if (_stopping || !IsListening) return;

            FinishListening();
            if (status != WinSR.SpeechRecognitionResultStatus.Success &&
                status != WinSR.SpeechRecognitionResultStatus.UserCanceled)
            {
                ErrorOccurred?.Invoke(this, "Dinleme sona erdi: " + DescribeStatus(status));
            }
        });
    }

    private void FinishListening()
    {
        DisposeRecognizer();
        if (!IsListening) return;

        IsListening = false;
        AudioLevelChanged?.Invoke(this, 0);
        ListeningChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string DescribeStatus(WinSR.SpeechRecognitionResultStatus status) => status switch
    {
        WinSR.SpeechRecognitionResultStatus.TopicLanguageNotSupported => "Bu dil serbest dikte için desteklenmiyor.",
        WinSR.SpeechRecognitionResultStatus.NetworkFailure => "İnternet bağlantısı gerekli (çevrimiçi konuşma tanıma).",
        WinSR.SpeechRecognitionResultStatus.MicrophoneUnavailable => "Mikrofon bulunamadı veya kullanılamıyor.",
        WinSR.SpeechRecognitionResultStatus.AudioQualityFailure => "Ses kalitesi yetersiz.",
        WinSR.SpeechRecognitionResultStatus.TimeoutExceeded => "Uzun süre konuşma algılanmadı.",
        WinSR.SpeechRecognitionResultStatus.PauseLimitExceeded => "Uzun süre konuşma algılanmadı.",
        _ => status.ToString()
    };

    private void DisposeRecognizer()
    {
        if (_recognizer == null) return;

        WinSR.SpeechRecognizer recognizer = _recognizer;
        _recognizer = null;

        recognizer.HypothesisGenerated -= Recognizer_HypothesisGenerated;
        recognizer.ContinuousRecognitionSession.ResultGenerated -= Session_ResultGenerated;
        recognizer.ContinuousRecognitionSession.Completed -= Session_Completed;
        recognizer.Dispose();
    }

    /// <summary>Windows tanıma olayları arka plan iş parçacığından gelir; UI iş parçacığına taşınır.</summary>
    private void PostToUi(Action action)
    {
        if (_uiContext != null)
            _uiContext.Post(_ => action(), null);
        else
            action();
    }

    public void Dispose()
    {
        _stopping = true;
        DisposeRecognizer();
    }
}

/// <summary>
/// Vosk (açık kaynak, çevrimdışı) ile konuşma tanıma. Windows'un konuşma bileşenlerine ihtiyaç duymaz.
/// Mikrofon sesi NAudio ile 16 kHz / 16 bit / mono olarak alınır ve parça parça Vosk'a verilir.
/// Dil modeli ilk kullanımda internetten indirilir (~35-40 MB) ve
/// %LOCALAPPDATA%\YMH219-SpeechApp\models klasöründe saklanır; sonrasında internet gerekmez.
/// </summary>
public sealed class VoskSpeechToTextEngine : ISpeechToTextEngine
{
    private const int SampleRate = 16000;

    /// <summary>İndirilebilir dil modeli bilgisi.</summary>
    private sealed class VoskModelInfo
    {
        public VoskModelInfo(string tag, string name, string folderName, string url)
        {
            Tag = tag; Name = name; FolderName = folderName; Url = url;
        }

        public string Tag { get; }
        public string Name { get; }
        public string FolderName { get; }
        public string Url { get; }
    }

    private static readonly VoskModelInfo[] AvailableModels =
    {
        new VoskModelInfo("tr-TR", "Türkçe", "vosk-model-small-tr-0.3",
            "https://alphacephei.com/vosk/models/vosk-model-small-tr-0.3.zip"),
        new VoskModelInfo("en-US", "English", "vosk-model-small-en-us-0.15",
            "https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip")
    };

    private static readonly string ModelsRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YMH219-SpeechApp", "models");

    private readonly SynchronizationContext _uiContext;
    private readonly object _recognizerLock = new object();

    private Vosk.Model _model;
    private string _loadedModelFolder;
    private Vosk.VoskRecognizer _recognizer;
    private WaveInEvent _waveIn;

    public VoskSpeechToTextEngine()
    {
        _uiContext = SynchronizationContext.Current;
    }

    public string EngineName => "Vosk, çevrimdışı";
    public bool IsListening { get; private set; }

    /// <summary>Kullanılacak mikrofon: -1 = Windows'un varsayılan kayıt cihazı, 0.. = listedeki cihaz.</summary>
    public int DeviceNumber { get; set; } = -1;

    /// <summary>Bilgisayardaki kayıt cihazlarının adları (sıra = DeviceNumber).</summary>
    public static List<string> GetMicrophoneNames()
    {
        var names = new List<string>();
        for (int i = 0; i < WaveInEvent.DeviceCount; i++)
            names.Add(WaveInEvent.GetCapabilities(i).ProductName);
        return names;
    }

    public event EventHandler<SpeechResult> Recognized;
    public event EventHandler<string> Hypothesized;
    public event EventHandler<int> AudioLevelChanged;
    public event EventHandler<string> ErrorOccurred;
    public event EventHandler ListeningChanged;
    public event EventHandler<string> StatusMessage;

    public List<RecognitionLanguage> GetLanguages() =>
        AvailableModels
            .Select(m => new RecognitionLanguage(m.Tag, m.Name, this, m))
            .ToList();

    public async Task StartAsync(RecognitionLanguage language)
    {
        if (IsListening) return;

        var info = (VoskModelInfo)language.EngineData;

        if (WaveInEvent.DeviceCount == 0)
            throw new SpeechServiceException(
                "Mikrofon bulunamadı. Bir mikrofon bağlayın ve Windows ses ayarlarında etkin olduğundan emin olun.");

        try
        {
            string modelPath = await EnsureModelDownloadedAsync(info);

            if (_model == null || _loadedModelFolder != info.FolderName)
            {
                OnStatus("Dil modeli yükleniyor...");
                Vosk.Vosk.SetLogLevel(-1); // Vosk'un konsol çıktısını kapat
                Vosk.Model model = await Task.Run(() => new Vosk.Model(modelPath));
                _model?.Dispose();
                _model = model;
                _loadedModelFolder = info.FolderName;
            }

            lock (_recognizerLock)
            {
                _recognizer = new Vosk.VoskRecognizer(_model, SampleRate);
                _recognizer.SetWords(true); // Kelime bazlı güven skorları için
            }

            _waveIn = new WaveInEvent
            {
                DeviceNumber = DeviceNumber,
                WaveFormat = new WaveFormat(SampleRate, 16, 1),
                BufferMilliseconds = 100
            };
            _waveIn.DataAvailable += WaveIn_DataAvailable;
            _waveIn.RecordingStopped += WaveIn_RecordingStopped;
            _waveIn.StartRecording();
        }
        catch (SpeechServiceException)
        {
            Cleanup();
            OnStatus(string.Empty);
            throw;
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is BadImageFormatException || ex is TypeInitializationException)
        {
            Cleanup();
            OnStatus(string.Empty);
            throw new SpeechServiceException("Vosk kütüphanesi yüklenemedi (projenin x64 olarak derlendiğinden emin olun): " + ex.Message, ex);
        }
        catch (Exception ex)
        {
            Cleanup();
            OnStatus(string.Empty);
            throw new SpeechServiceException("Mikrofon veya konuşma tanıma başlatılamadı: " + ex.Message, ex);
        }

        IsListening = true;
        OnStatus(string.Empty);
        ListeningChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task StopAsync()
    {
        if (!IsListening) return Task.CompletedTask;

        try
        {
            _waveIn?.StopRecording();
        }
        catch (Exception)
        {
            // Kayıt zaten durmuş olabilir
        }

        // Son konuşma parçasının sonucunu da al
        string finalJson = null;
        lock (_recognizerLock)
        {
            if (_recognizer != null)
                finalJson = _recognizer.FinalResult();
        }
        if (finalJson != null)
            RaiseIfText(finalJson);

        Cleanup();
        IsListening = false;
        AudioLevelChanged?.Invoke(this, 0);
        ListeningChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <summary>Mikrofon her 100 ms'de bir ses parçası verir (arka plan iş parçacığında).</summary>
    private void WaveIn_DataAvailable(object sender, WaveInEventArgs e)
    {
        int level = CalculateLevel(e.Buffer, e.BytesRecorded);
        string resultJson = null;
        string partialJson = null;

        lock (_recognizerLock)
        {
            if (_recognizer == null) return;

            // true dönerse bir cümle/ifade tamamlanmıştır
            if (_recognizer.AcceptWaveform(e.Buffer, e.BytesRecorded))
                resultJson = _recognizer.Result();
            else
                partialJson = _recognizer.PartialResult();
        }

        PostToUi(() => AudioLevelChanged?.Invoke(this, level));

        if (resultJson != null)
        {
            PostToUi(() => RaiseIfText(resultJson));
        }
        else if (partialJson != null)
        {
            string partial = ReadJsonString(partialJson, "partial");
            PostToUi(() => Hypothesized?.Invoke(this, partial));
        }
    }

    /// <summary>Kayıt beklenmedik şekilde durursa (ör. mikrofon çıkarıldı) kullanıcı bilgilendirilir.</summary>
    private void WaveIn_RecordingStopped(object sender, StoppedEventArgs e)
    {
        if (e.Exception != null)
            PostToUi(() => ErrorOccurred?.Invoke(this, "Mikrofon kaydı durdu: " + e.Exception.Message));
    }

    private void RaiseIfText(string resultJson)
    {
        string text = ReadJsonString(resultJson, "text");
        if (string.IsNullOrWhiteSpace(text))
            return;

        Recognized?.Invoke(this, new SpeechResult(text, ReadAverageConfidence(resultJson)));
    }

    /// <summary>Model yoksa internetten indirir ve açar; model klasörünün yolunu döndürür.</summary>
    private async Task<string> EnsureModelDownloadedAsync(VoskModelInfo info)
    {
        string modelDir = Path.Combine(ModelsRoot, info.FolderName);
        if (Directory.Exists(modelDir) && Directory.EnumerateFileSystemEntries(modelDir).Any())
            return modelDir;

        Directory.CreateDirectory(ModelsRoot);
        string zipPath = Path.Combine(ModelsRoot, info.FolderName + ".zip");

        try
        {
            OnStatus($"{info.Name} dil modeli indiriliyor (ilk kullanım)...");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            using (HttpResponseMessage response = await http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                long? total = response.Content.Headers.ContentLength;

                using (Stream source = await response.Content.ReadAsStreamAsync())
                using (FileStream target = File.Create(zipPath))
                {
                    var buffer = new byte[81920];
                    long received = 0;
                    int lastPercent = -1;
                    int read;
                    while ((read = await source.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        await target.WriteAsync(buffer, 0, read);
                        received += read;
                        if (total > 0)
                        {
                            int percent = (int)(received * 100 / total.Value);
                            if (percent != lastPercent && percent % 5 == 0)
                            {
                                lastPercent = percent;
                                OnStatus($"{info.Name} dil modeli indiriliyor... %{percent}");
                            }
                        }
                    }
                }
            }

            OnStatus("Dil modeli açılıyor...");
            await Task.Run(() =>
            {
                if (Directory.Exists(modelDir))
                    Directory.Delete(modelDir, true);
                ZipFile.ExtractToDirectory(zipPath, ModelsRoot);
            });
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
        {
            throw new SpeechServiceException(
                "Dil modeli indirilemedi. İnternet bağlantınızı kontrol edip tekrar deneyin.\n\nAyrıntı: " + ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
        {
            throw new SpeechServiceException("Dil modeli kaydedilemedi veya açılamadı: " + ex.Message, ex);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch (IOException) { }
        }

        if (!Directory.Exists(modelDir))
            throw new SpeechServiceException("Dil modeli beklenen klasörde bulunamadı: " + modelDir);

        return modelDir;
    }

    /// <summary>16 bit ses örneklerinin en yüksek genliğini 0-100 aralığına çevirir.</summary>
    private static int CalculateLevel(byte[] buffer, int bytes)
    {
        int peak = 0;
        for (int i = 0; i + 1 < bytes; i += 2)
        {
            int sample = Math.Abs((int)BitConverter.ToInt16(buffer, i));
            if (sample > peak) peak = sample;
        }
        return Math.Min(100, peak * 200 / 32768); // Konuşma sesi genelde düşük olduğundan 2 kat ölçeklenir
    }

    private static string ReadJsonString(string json, string property)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(property, out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    /// <summary>Vosk her kelime için güven değeri verir; ortalaması sonuç güveni olarak kullanılır.</summary>
    private static float ReadAverageConfidence(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("result", out JsonElement words) || words.GetArrayLength() == 0)
                return 1f;

            double sum = 0;
            int count = 0;
            foreach (JsonElement word in words.EnumerateArray())
            {
                if (word.TryGetProperty("conf", out JsonElement conf))
                {
                    sum += conf.GetDouble();
                    count++;
                }
            }
            return count == 0 ? 1f : (float)(sum / count);
        }
        catch (JsonException)
        {
            return 1f;
        }
    }

    private void OnStatus(string message) => StatusMessage?.Invoke(this, message);

    private void Cleanup()
    {
        if (_waveIn != null)
        {
            _waveIn.DataAvailable -= WaveIn_DataAvailable;
            _waveIn.RecordingStopped -= WaveIn_RecordingStopped;
            _waveIn.Dispose();
            _waveIn = null;
        }

        lock (_recognizerLock)
        {
            _recognizer?.Dispose();
            _recognizer = null;
        }
    }

    /// <summary>NAudio olayları arka plan iş parçacığından gelir; UI iş parçacığına taşınır.</summary>
    private void PostToUi(Action action)
    {
        if (_uiContext != null)
            _uiContext.Post(_ => action(), null);
        else
            action();
    }

    public void Dispose()
    {
        Cleanup();
        _model?.Dispose();
        _model = null;
    }
}

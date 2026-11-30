using System.Text;
using SpeechApp.Services;

namespace SpeechApp;

/// <summary>
/// Sol tarafta Text-to-Speech, sağ tarafta Speech-to-Text bölümü bulunan ana form.
/// Alt durum çubuğu hangi işlemin aktif olduğunu gösterir.
/// </summary>
public class MainForm : Form
{
    // Kullanılabilen tüm metin okuma motorları (SAPI + Windows) ve seçili sesin motoru
    private readonly List<ITextToSpeechService> _ttsEngines = new List<ITextToSpeechService>();
    private ITextToSpeechService _tts;
    private Label _voiceHintLabel;
    // Form oluşturulduktan sonra (UI iş parçacığı hazırken) InitializeSpeechToText içinde oluşturulur
    private SpeechToTextService _stt;

    // TTS kontrolleri
    private RichTextBox _ttsInput;
    private ComboBox _voiceCombo;
    private TrackBar _rateBar;
    private TrackBar _volumeBar;
    private Label _rateValue;
    private Label _volumeValue;
    private Button _speakButton;
    private Button _pauseButton;
    private Button _stopButton;
    private Button _ttsClearButton;
    private Button _ttsSaveButton;
    private Label _ttsStatus;

    // STT kontrolleri
    private ComboBox _recognizerCombo;
    private ComboBox _micCombo;
    private Button _listenButton;
    private Button _listenStopButton;
    private Button _sttClearButton;
    private Button _sttSaveButton;
    private ProgressBar _levelBar;
    private Label _hypothesisLabel;
    private Label _sttStatus;
    private RichTextBox _sttOutput;
    private ListBox _resultList;

    private ToolStripStatusLabel _activeOperationLabel;

    public MainForm()
    {
        Text = "YMH219 - Speech-to-Text / Text-to-Speech";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1100, 680);
        MinimumSize = new Size(950, 600);
        Font = new Font("Segoe UI", 9.5f);

        BuildUi();
        InitializeTextToSpeech();
        InitializeSpeechToText();
        UpdateActiveOperation();
    }

    #region Arayüz

    private void BuildUi()
    {
        var status = new StatusStrip();
        _activeOperationLabel = new ToolStripStatusLabel { Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        status.Items.Add(_activeOperationLabel);

        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8) };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        columns.Controls.Add(BuildTtsGroup(), 0, 0);
        columns.Controls.Add(BuildSttGroup(), 1, 0);

        Controls.Add(columns);
        Controls.Add(status);
    }

    private Control BuildTtsGroup()
    {
        var group = new GroupBox { Text = "Text-to-Speech (Metni Sesli Oku)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _ttsInput = new RichTextBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 11),
            Text = "Merhaba! Bu uygulama Nesne Tabanlı Programlama dersi için hazırlanmıştır. " +
                   "Buraya yazdığınız metin seçtiğiniz sesle okunur."
        };

        // Ses seçimi
        var voiceRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        _voiceCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
        _voiceCombo.SelectedIndexChanged += VoiceCombo_SelectedIndexChanged;
        _voiceHintLabel = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(8, 7, 3, 3) };
        voiceRow.Controls.Add(MakeLabel("Ses:"));
        voiceRow.Controls.Add(_voiceCombo);
        voiceRow.Controls.Add(_voiceHintLabel);

        // Hız ve ses seviyesi
        var sliders = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3 };
        sliders.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
        sliders.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sliders.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 45));
        _rateBar = new TrackBar { Minimum = -10, Maximum = 10, Value = 0, TickFrequency = 2, Dock = DockStyle.Fill };
        _volumeBar = new TrackBar { Minimum = 0, Maximum = 100, Value = 100, TickFrequency = 10, Dock = DockStyle.Fill };
        _rateValue = new Label { Text = "0", AutoSize = true, Anchor = AnchorStyles.Left };
        _volumeValue = new Label { Text = "100", AutoSize = true, Anchor = AnchorStyles.Left };
        _rateBar.ValueChanged += (s, e) => { _rateValue.Text = _rateBar.Value.ToString(); if (_tts != null) _tts.Rate = _rateBar.Value; };
        _volumeBar.ValueChanged += (s, e) => { _volumeValue.Text = _volumeBar.Value.ToString(); if (_tts != null) _tts.Volume = _volumeBar.Value; };
        sliders.Controls.Add(new Label { Text = "Hız:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        sliders.Controls.Add(_rateBar, 1, 0);
        sliders.Controls.Add(_rateValue, 2, 0);
        sliders.Controls.Add(new Label { Text = "Ses seviyesi:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        sliders.Controls.Add(_volumeBar, 1, 1);
        sliders.Controls.Add(_volumeValue, 2, 1);

        // Butonlar
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        _speakButton = MakeButton("Oku", Color.FromArgb(200, 230, 201));
        _pauseButton = MakeButton("Duraklat", Color.FromArgb(255, 236, 179));
        _stopButton = MakeButton("Durdur", Color.FromArgb(255, 205, 210));
        _ttsClearButton = MakeButton("Temizle", Color.WhiteSmoke);
        _ttsSaveButton = MakeButton("Metni Kaydet", Color.WhiteSmoke);
        _speakButton.Click += SpeakButton_Click;
        _pauseButton.Click += PauseButton_Click;
        _stopButton.Click += (s, e) => _tts?.Stop();
        _ttsClearButton.Click += (s, e) => { _tts?.Stop(); _ttsInput.Clear(); _ttsInput.Focus(); };
        _ttsSaveButton.Click += (s, e) => SaveTextToFile(_ttsInput.Text, "okunan_metin");
        buttons.Controls.AddRange(new Control[] { _speakButton, _pauseButton, _stopButton, _ttsClearButton, _ttsSaveButton });

        _ttsStatus = new Label { AutoSize = true, Font = new Font("Segoe UI", 10, FontStyle.Bold), Margin = new Padding(3, 6, 3, 3) };

        layout.Controls.Add(_ttsInput, 0, 0);
        layout.Controls.Add(voiceRow, 0, 1);
        layout.Controls.Add(sliders, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        layout.Controls.Add(_ttsStatus, 0, 4);
        group.Controls.Add(layout);
        return group;
    }

    private Control BuildSttGroup()
    {
        var group = new GroupBox { Text = "Speech-to-Text (Konuşmayı Metne Çevir)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // dil
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // butonlar
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // durum + seviye
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // tahmin
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));    // metin
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // başlık
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));    // zaman damgalı liste

        var langRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        _recognizerCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        _micCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        langRow.Controls.Add(MakeLabel("Tanıma dili:"));
        langRow.Controls.Add(_recognizerCombo);
        langRow.Controls.Add(MakeLabel("Mikrofon:"));
        langRow.Controls.Add(_micCombo);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        _listenButton = MakeButton("Dinlemeyi Başlat", Color.FromArgb(200, 230, 201));
        _listenStopButton = MakeButton("Durdur", Color.FromArgb(255, 205, 210));
        _sttClearButton = MakeButton("Temizle", Color.WhiteSmoke);
        _sttSaveButton = MakeButton("Metni Kaydet", Color.WhiteSmoke);
        _listenButton.Click += ListenButton_Click;
        _listenStopButton.Click += ListenStopButton_Click;
        _sttClearButton.Click += (s, e) => { _sttOutput.Clear(); _resultList.Items.Clear(); _hypothesisLabel.Text = string.Empty; };
        _sttSaveButton.Click += (s, e) => SaveTextToFile(BuildSttExport(), "taninan_metin");
        buttons.Controls.AddRange(new Control[] { _listenButton, _listenStopButton, _sttClearButton, _sttSaveButton });

        var statusRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        _sttStatus = new Label { AutoSize = true, Font = new Font("Segoe UI", 10, FontStyle.Bold), Margin = new Padding(3, 6, 15, 3) };
        _levelBar = new ProgressBar { Minimum = 0, Maximum = 100, Width = 160, Height = 18, Margin = new Padding(3, 7, 3, 3) };
        statusRow.Controls.Add(_sttStatus);
        statusRow.Controls.Add(MakeLabel("Mikrofon seviyesi:"));
        statusRow.Controls.Add(_levelBar);

        _hypothesisLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ForeColor = Color.Gray,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Italic)
        };

        _sttOutput = new RichTextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11) };
        _resultList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };

        layout.Controls.Add(langRow, 0, 0);
        layout.Controls.Add(buttons, 0, 1);
        layout.Controls.Add(statusRow, 0, 2);
        layout.Controls.Add(_hypothesisLabel, 0, 3);
        layout.Controls.Add(_sttOutput, 0, 4);
        layout.Controls.Add(MakeLabel("Tanıma sonuçları (zaman damgası ve güven skoru):"), 0, 5);
        layout.Controls.Add(_resultList, 0, 6);
        group.Controls.Add(layout);
        return group;
    }

    private static Label MakeLabel(string text) =>
        new Label { Text = text, AutoSize = true, Margin = new Padding(3, 7, 3, 3) };

    private static Button MakeButton(string text, Color color) =>
        new Button
        {
            Text = text,
            AutoSize = true,                       // Uzun yazılar ("Metni Kaydet") kesilmesin
            MinimumSize = new Size(105, 32),
            BackColor = color,
            FlatStyle = FlatStyle.Flat
        };

    #endregion

    #region Text-to-Speech

    private void InitializeTextToSpeech()
    {
        // 1) Klasik masaüstü sesleri (SAPI / System.Speech)
        try
        {
            AddEngine(new SapiTextToSpeechService());
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is PlatformNotSupportedException ||
                                   ex is System.Runtime.InteropServices.COMException)
        {
            // SAPI kullanılamazsa Windows motoru yine denenir
        }

        // 2) Windows 10/11 konuşma altyapısı (Türkçe "Microsoft Tolga" sesi burada bulunur)
        if (WindowsTextToSpeechService.IsAvailable())
        {
            try
            {
                var windowsEngine = new WindowsTextToSpeechService();
                windowsEngine.PlaybackFailed += (s, message) => RunOnUi(() => ShowError(message));
                AddEngine(windowsEngine);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
            {
                // Windows motoru başlatılamadı; SAPI sesleriyle devam edilir
            }
        }

        List<TtsVoice> voices = _ttsEngines.SelectMany(engine => engine.GetVoices()).ToList();
        foreach (TtsVoice voice in voices)
            _voiceCombo.Items.Add(voice);

        if (voices.Count == 0)
        {
            ShowError("Bilgisayarda yüklü metin okuma sesi bulunamadı veya ses servisi başlatılamadı.");
            UpdateTtsControls();
            return;
        }

        // Türkçe ses varsa varsayılan olarak onu seç
        int turkish = voices.FindIndex(v => v.IsTurkish);
        _voiceCombo.SelectedIndex = turkish >= 0 ? turkish : 0;

        if (turkish < 0)
        {
            _voiceHintLabel.Text = "Türkçe ses yüklü değil (Ayarlar > Saat ve dil > Konuşma > Ses ekle > Türkçe)";
            _voiceHintLabel.ForeColor = Color.DarkOrange;
        }

        UpdateTtsControls();
    }

    private void AddEngine(ITextToSpeechService engine)
    {
        engine.StateChanged += (s, e) => RunOnUi(() => { UpdateTtsControls(); UpdateActiveOperation(); });
        engine.WordSpoken += (s, e) => RunOnUi(() =>
        {
            // Yalnızca seçili motorun kelime olayları vurgulanır
            if (ReferenceEquals(s, _tts))
                HighlightWord(e.Position, e.Length);
        });
        _ttsEngines.Add(engine);
    }

    private void VoiceCombo_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (!(_voiceCombo.SelectedItem is TtsVoice voice)) return;

        try
        {
            _tts?.Stop();
            _tts = voice.Engine;           // Sesin ait olduğu motora geç
            _tts.SelectVoice(voice);
            _tts.Rate = _rateBar.Value;    // Mevcut hız ve ses ayarlarını yeni motora uygula
            _tts.Volume = _volumeBar.Value;

            _voiceHintLabel.Text = voice.IsTurkish ? "Türkçe ses seçili" : string.Empty;
            _voiceHintLabel.ForeColor = Color.ForestGreen;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
        {
            ShowError("Ses seçilemedi: " + ex.Message);
        }
        UpdateTtsControls();
    }

    private async void SpeakButton_Click(object sender, EventArgs e)
    {
        if (_tts == null) return;

        if (string.IsNullOrWhiteSpace(_ttsInput.Text))
        {
            MessageBox.Show("Lütfen okunacak bir metin yazın.", "Uyarı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            ClearHighlight();
            await _tts.SpeakAsync(_ttsInput.Text);
        }
        catch (Exception ex)
        {
            // async void olay işleyicisinde yakalanmayan hata uygulamayı kapatır; bu yüzden hepsi yakalanır
            ShowError("Metin okunamadı: " + ex.Message);
        }
    }

    private void PauseButton_Click(object sender, EventArgs e)
    {
        if (_tts == null) return;

        if (_tts.State == TtsState.Speaking)
            _tts.Pause();
        else if (_tts.State == TtsState.Paused)
            _tts.Resume();
    }

    private void UpdateTtsControls()
    {
        bool available = _tts != null && _voiceCombo.Items.Count > 0;
        TtsState state = _tts?.State ?? TtsState.Idle;

        _speakButton.Enabled = available && state == TtsState.Idle;
        _pauseButton.Enabled = available && state != TtsState.Idle;
        _pauseButton.Text = state == TtsState.Paused ? "Devam Et" : "Duraklat";
        _stopButton.Enabled = available && state != TtsState.Idle;
        _voiceCombo.Enabled = available && state == TtsState.Idle;
        _ttsInput.ReadOnly = state != TtsState.Idle; // Okurken metin değişmesin (vurgulama bozulmasın)

        if (state == TtsState.Idle)
            ClearHighlight();

        (_ttsStatus.Text, _ttsStatus.ForeColor) = !available
            ? ("Durum: Kullanılamıyor", Color.Firebrick)
            : state switch
            {
                TtsState.Speaking => ("Durum: Okunuyor...", Color.ForestGreen),
                TtsState.Paused => ("Durum: Duraklatıldı", Color.DarkOrange),
                _ => ("Durum: Beklemede", Color.Gray)
            };
    }

    private void HighlightWord(int position, int length)
    {
        if (position < 0 || position + length > _ttsInput.TextLength) return;

        ClearHighlight();
        _ttsInput.Select(position, length);
        _ttsInput.SelectionBackColor = Color.Gold;
        _ttsInput.Select(position, 0);
    }

    private void ClearHighlight()
    {
        int caret = _ttsInput.SelectionStart;
        _ttsInput.SelectAll();
        _ttsInput.SelectionBackColor = _ttsInput.BackColor;
        _ttsInput.Select(Math.Min(caret, _ttsInput.TextLength), 0);
    }

    #endregion

    #region Speech-to-Text

    private void InitializeSpeechToText()
    {
        _stt = new SpeechToTextService();
        _stt.Recognized += (s, result) => RunOnUi(() => AddRecognitionResult(result));
        _stt.Hypothesized += (s, text) => RunOnUi(() => _hypothesisLabel.Text = string.IsNullOrEmpty(text) ? "" : "Algılanıyor: " + text);
        _stt.AudioLevelChanged += (s, level) => RunOnUi(() => _levelBar.Value = Math.Clamp(level, 0, 100));
        _stt.ListeningChanged += (s, e) => RunOnUi(() => { UpdateSttControls(); UpdateActiveOperation(); });
        _stt.ErrorOccurred += (s, message) => RunOnUi(async () => { await StopListeningAsync(); ShowError(message); });
        // Model indirme / yükleme gibi ara durumlar tahmin satırında gösterilir
        _stt.StatusMessage += (s, message) => RunOnUi(() =>
        {
            _hypothesisLabel.Text = message;
            _sttStatus.Text = string.IsNullOrEmpty(message) ? _sttStatus.Text : "Durum: Hazırlanıyor...";
            _sttStatus.ForeColor = Color.DarkOrange;
        });

        // Mikrofon listesi: ilk seçenek Windows'un varsayılan kayıt cihazı
        _micCombo.Items.Add("Windows varsayılanı");
        foreach (string name in SpeechToTextService.GetMicrophoneNames())
            _micCombo.Items.Add(name);
        _micCombo.SelectedIndexChanged += (s, e) => _stt.MicrophoneDeviceNumber = _micCombo.SelectedIndex - 1;
        _micCombo.SelectedIndex = 0;

        List<RecognitionLanguage> languages = _stt.GetLanguages();
        foreach (RecognitionLanguage language in languages)
            _recognizerCombo.Items.Add(language);

        if (languages.Count > 0)
        {
            // Öncelik: Türkçe, sonra İngilizce (ABD), sonra ilk dil
            int index = languages.FindIndex(l => l.IsTurkish);
            if (index < 0) index = languages.FindIndex(l => l.Tag.Equals("en-US", StringComparison.OrdinalIgnoreCase));
            _recognizerCombo.SelectedIndex = index >= 0 ? index : 0;
        }

        UpdateSttControls();
    }

    private async void ListenButton_Click(object sender, EventArgs e)
    {
        var language = _recognizerCombo.SelectedItem as RecognitionLanguage;
        _listenButton.Enabled = false; // Başlatılırken iki kez basılmasın
        try
        {
            await _stt.StartAsync(language);
        }
        catch (SpeechServiceException ex)
        {
            ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            // async void olay işleyicisinde yakalanmayan hata uygulamayı kapatır
            ShowError("Konuşma tanıma başlatılamadı: " + ex.Message);
        }
        UpdateSttControls();
    }

    private async void ListenStopButton_Click(object sender, EventArgs e)
    {
        await StopListeningAsync();
    }

    private async Task StopListeningAsync()
    {
        try
        {
            await _stt.StopAsync();
        }
        catch (Exception ex)
        {
            ShowError("Dinleme durdurulamadı: " + ex.Message);
        }
        UpdateSttControls();
    }

    private void AddRecognitionResult(SpeechResult result)
    {
        _hypothesisLabel.Text = string.Empty;

        if (_sttOutput.TextLength > 0 && !_sttOutput.Text.EndsWith(" "))
            _sttOutput.AppendText(" ");
        _sttOutput.AppendText(result.Text);
        _sttOutput.ScrollToCaret();

        _resultList.Items.Add(result);
        _resultList.TopIndex = _resultList.Items.Count - 1;
    }

    private void UpdateSttControls()
    {
        bool available = _recognizerCombo.Items.Count > 0;
        bool listening = _stt != null && _stt.IsListening;

        _listenButton.Enabled = available && !listening;
        _listenStopButton.Enabled = listening;
        _recognizerCombo.Enabled = available && !listening;
        _micCombo.Enabled = !listening;
        if (!listening)
        {
            _levelBar.Value = 0;
            _hypothesisLabel.Text = string.Empty;
        }

        if (!available)
        {
            _sttStatus.Text = "Durum: Kullanılabilir tanıma dili yok";
            _sttStatus.ForeColor = Color.Firebrick;
        }
        else
        {
            _sttStatus.Text = listening ? "Durum: Dinleniyor..." : "Durum: Beklemede";
            _sttStatus.ForeColor = listening ? Color.ForestGreen : Color.Gray;
        }
    }

    private string BuildSttExport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Tanınan metin:");
        sb.AppendLine(_sttOutput.Text);
        sb.AppendLine();
        sb.AppendLine("Zaman damgalı sonuçlar:");
        foreach (object item in _resultList.Items)
            sb.AppendLine(item.ToString());
        return sb.ToString();
    }

    #endregion

    #region Ortak yardımcılar

    private void UpdateActiveOperation()
    {
        var active = new List<string>();
        if (_tts != null && _tts.State == TtsState.Speaking) active.Add("Metin okunuyor");
        if (_tts != null && _tts.State == TtsState.Paused) active.Add("Okuma duraklatıldı");
        if (_stt != null && _stt.IsListening) active.Add("Mikrofon dinleniyor");

        _activeOperationLabel.Text = "Aktif işlem: " + (active.Count == 0 ? "Yok (beklemede)" : string.Join(" | ", active));
        _activeOperationLabel.ForeColor = active.Count == 0 ? Color.DimGray : Color.ForestGreen;
    }

    private void SaveTextToFile(string text, string defaultName)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            MessageBox.Show("Kaydedilecek metin yok.", "Bilgi", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "Metin dosyası (*.txt)|*.txt",
            FileName = $"{defaultName}_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            File.WriteAllText(dialog.FileName, text, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ShowError("Dosya kaydedilemedi: " + ex.Message);
        }
    }

    private void ShowError(string message)
    {
        MessageBox.Show(this, message, "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed || Disposing) return;
        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch (InvalidOperationException) { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _stt?.Dispose();
        foreach (ITextToSpeechService engine in _ttsEngines)
            engine.Dispose();
        base.OnFormClosing(e);
    }

    #endregion
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using VideoEnhancer.Core;

namespace VideoEnhancer.App;

public partial class MainWindow : Window
{
    private readonly VideoPipeline _pipeline = new();
    private CancellationTokenSource? _active;
    private readonly Stopwatch _watch = new();
    private readonly DispatcherTimer _timer;
    private string? _result;
    private bool _closeWhenDone;
    private string _settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoEnhancerLocal","settings.json");
    private bool _uiReady;
    private sealed record Settings(string Ffmpeg, string Ai, string Models, string Work,
        bool Standard = false, bool Anime = false, int Crf = 20, int Tile = 0);
    public MainWindow()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_,_) => Elapsed.Text = "Geçen süre: " + _watch.Elapsed.ToString(@"hh\:mm\:ss");
        LoadSettings();
        AutoFind();
        _uiReady = true;
        RefreshToolStatus();
    }
    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsFile)) return;
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_settingsFile));
            if (s == null) return;
            FfmpegPath.Text = s.Ffmpeg; AiPath.Text = s.Ai; ModelsPath.Text = s.Models; WorkPath.Text = s.Work;
            if (s.Standard) ModeStandard.IsChecked = true;
            if (s.Anime) ModelAnime.IsChecked = true;
            if (s.Crf == 18) QualityHigh.IsChecked = true;
            else if (s.Crf == 23) QualitySmall.IsChecked = true;
            switch (s.Tile) { case 256: Tile256.IsChecked = true; break; case 128: Tile128.IsChecked = true; break; case 64: Tile64.IsChecked = true; break; case 32: Tile32.IsChecked = true; break; }
        }
        catch { /* Invalid settings do not prevent opening the app. */ }
    }
    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
            File.WriteAllText(_settingsFile,JsonSerializer.Serialize(new Settings(FfmpegPath.Text,AiPath.Text,ModelsPath.Text,WorkPath.Text,SelectedMode == ProcessingMode.Standard,ModelAnime.IsChecked == true,SelectedQuality,SelectedTile)));
        }
        catch { /* The chosen paths remain valid during this session. */ }
    }
    private void AutoFind()
    {
        var roots = new List<string> { Environment.CurrentDirectory, AppContext.BaseDirectory };
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null && roots.Count < 10; dir = dir.Parent) roots.Add(dir.FullName);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(FfmpegPath.Text))
            {
                var p = Path.Combine(root,"tools","ffmpeg","bin","ffmpeg.exe"); if (File.Exists(p)) FfmpegPath.Text = p;
            }
            if (string.IsNullOrWhiteSpace(AiPath.Text))
            {
                var p = Path.Combine(root,"tools","realesrgan","realesrgan-ncnn-vulkan.exe"); if (File.Exists(p)) AiPath.Text = p;
            }
        }
    }
    private ProcessingMode SelectedMode => ModeStandard.IsChecked == true ? ProcessingMode.Standard : ProcessingMode.Ai;
    private string SelectedModel => ModelAnime.IsChecked == true ? "realesrgan-x4plus-anime" : "realesrgan-x4plus";
    private OutputSize SelectedSize => Size4K.IsChecked == true ? OutputSize.UltraHd : SizeHd.IsChecked == true ? OutputSize.FullHd : OutputSize.Double;
    private int SelectedQuality => QualityHigh.IsChecked == true ? 18 : QualitySmall.IsChecked == true ? 23 : 20;
    private int SelectedTile => Tile32.IsChecked == true ? 32 : Tile64.IsChecked == true ? 64 : Tile128.IsChecked == true ? 128 : Tile256.IsChecked == true ? 256 : 0;

    private void RefreshToolStatus()
    {
        AiOptions.IsEnabled = SelectedMode == ProcessingMode.Ai;
        HeaderSubtitle.Text = SelectedMode == ProcessingMode.Ai ? "Yapay zekâ ile video iyileştirme" : "FFmpeg ile video iyileştirme";
        try
        {
            GetTools().Validate(SelectedMode,SelectedModel);
            ToolStatus.Text = "Gerekli dosyalar bulundu.";
            MainToolStatus.Text = SelectedMode == ProcessingMode.Ai ? "AI araçları hazır · Çevrimdışı" : "FFmpeg hazır · Çevrimdışı";
        }
        catch (Exception ex)
        {
            ToolStatus.Text = ex.Message;
            MainToolStatus.Text = "Ayarlar: eksik araçları seçin.";
        }
    }
    private void ToggleSettings(object sender, RoutedEventArgs e)
    {
        if (_active != null) return;
        bool showSettings = SettingsView.Visibility != Visibility.Visible;
        if (!showSettings) SaveSettings();
        SettingsView.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
        SettingsActions.Visibility = SettingsView.Visibility;
        MainView.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
        MainActions.Visibility = MainView.Visibility;
        SettingsButton.Content = showSettings ? "Geri" : "Ayarlar";
        RefreshToolStatus();
        if (showSettings) SettingsView.ScrollToTop();
        else MainView.ScrollToTop();
    }
    private void ToggleAdvanced(object sender, RoutedEventArgs e)
    {
        bool show = AdvancedPanel.Visibility != Visibility.Visible;
        AdvancedPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        AdvancedButton.Content = show ? "Gelişmiş seçenekleri gizle" : "Gelişmiş seçenekleri göster";
        if (show) AdvancedPanel.BringIntoView();
    }
    private void OpenDownload(string url)
    {
        try { Process.Start(new ProcessStartInfo { FileName=url,UseShellExecute=true }); }
        catch (Exception ex) { ToolStatus.Text=ex.Message; }
    }
    private void DownloadFfmpeg(object sender, RoutedEventArgs e) => OpenDownload("https://ffmpeg.org/download.html#build-windows");
    private void DownloadAi(object sender, RoutedEventArgs e) => OpenDownload("https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip");
    private ToolPaths GetTools()
    {
        if (string.IsNullOrWhiteSpace(FfmpegPath.Text)) throw new ArgumentException("FFmpeg .exe dosyasını seçin.");
        return ToolPaths.FromExecutables(FfmpegPath.Text.Trim(),AiPath.Text.Trim(),ModelsPath.Text.Trim());
    }
    private void SetSource(string path)
    {
        if (!File.Exists(path)) return;
        InputPath.Text = path;
        string name = Path.GetFileNameWithoutExtension(path) + "_enhanced";
        string folder = Path.GetDirectoryName(path)!;
        string candidate = Path.Combine(folder,name+".mp4");
        int i = 2;
        while (File.Exists(candidate)) candidate = Path.Combine(folder,$"{name}_{i++}.mp4");
        OutputPath.Text = candidate;
        double mb = new FileInfo(path).Length / (1024d * 1024d);
        MediaInfo.Text = $"{Path.GetFileName(path)} • {mb:N1} MB";
    }
    private void PickInput(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title="Kaynak video", Filter="Video dosyaları|*.mp4;*.mov;*.mkv;*.avi;*.m4v;*.webm;*.mts;*.m2ts;*.mpg;*.mpeg;*.wmv;*.flv|Tüm dosyalar|*.*" };
        if (d.ShowDialog(this) == true) SetSource(d.FileName);
    }
    private void PickOutput(object sender, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { Title="Çıktı videosu", Filter="MP4 video|*.mp4", DefaultExt=".mp4", AddExtension=true, FileName=string.IsNullOrWhiteSpace(OutputPath.Text)?"enhanced.mp4":Path.GetFileName(OutputPath.Text), OverwritePrompt=false };
        if (d.ShowDialog(this) != true) return;
        if (File.Exists(d.FileName) || Directory.Exists(d.FileName))
        {
            Status.Text="Yeni bir çıktı dosyası seçin.";
            Details.Text="Mevcut dosyanın üzerine yazılmaz.";
            Details.Visibility=Visibility.Visible;
            return;
        }
        OutputPath.Text=d.FileName;
    }
    private void PickFfmpeg(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title="FFmpeg'i seçin",Filter="FFmpeg|ffmpeg.exe|EXE|*.exe" }; if (d.ShowDialog(this)==true){FfmpegPath.Text=d.FileName; SaveSettings(); RefreshToolStatus();}
    }
    private void PickAi(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title="Real-ESRGAN'ı seçin",Filter="Real-ESRGAN|realesrgan-ncnn-vulkan.exe|EXE|*.exe" }; if(d.ShowDialog(this)==true){AiPath.Text=d.FileName; ModelsPath.Text=Path.Combine(Path.GetDirectoryName(d.FileName)!,"models"); SaveSettings(); RefreshToolStatus();}
    }
    private void PickModels(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title="Model klasörü" }; if(d.ShowDialog(this)==true){ModelsPath.Text=d.FolderName; SaveSettings(); RefreshToolStatus();}
    }
    private void PickWork(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title="Geçici çalışma klasörü" }; if(d.ShowDialog(this)==true){WorkPath.Text=d.FolderName; SaveSettings();}
    }
    private void CheckTools(object sender, RoutedEventArgs e)
    {
        RefreshToolStatus(); SaveSettings();
    }
    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (_uiReady) RefreshToolStatus();
    }
    private void Window_DragOver(object sender, DragEventArgs e) { e.Effects = _active == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled=true; }
    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (_active == null && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length == 1)
        {
            if (SettingsView.Visibility == Visibility.Visible) ToggleSettings(sender,e);
            SetSource(files[0]);
        }
    }
    private async void Run(object sender, RoutedEventArgs e)
    {
        if (_active != null) return;
        JobOptions job;
        try
        {
            job = new(InputPath.Text.Trim(),OutputPath.Text.Trim(),GetTools(),SelectedMode,SelectedSize,
                SelectedQuality,SelectedModel,SelectedTile,Preview.IsChecked == true,WorkPath.Text.Trim());
            job.Validate();
        }
        catch(Exception ex) { Status.Text="Başlatılamadı"; Details.Text=ex.Message; Details.Visibility=Visibility.Visible; Details.BringIntoView(); return; }
        SaveSettings();
        using var cts = new CancellationTokenSource(); _active=cts; _result=null;
        InputPanel.IsEnabled=false; ToolsPanel.IsEnabled=false; SettingsButton.IsEnabled=false; RunButton.IsEnabled=false; CancelButton.IsEnabled=true; OpenResult.IsEnabled=false; OpenResult.Visibility=Visibility.Collapsed;
        Details.Visibility=Visibility.Collapsed; Details.Text=""; Progress.Value=0; Progress.IsIndeterminate=false; PercentText.Text="0%"; FrameCount.Text="";
        _watch.Restart(); _timer.Start();
        var reporter = new System.Progress<JobProgress>(p =>
        {
            if (_active != cts || cts.IsCancellationRequested) return;
            Progress.IsIndeterminate=p.Percent==null;
            if (p.Percent is double val) {Progress.Value=val; PercentText.Text=$"{val:0}%";} else PercentText.Text="…";
            Status.Text=p.Message;
            FrameCount.Text=p.Total is long total ? $"{p.Frames:N0} / ~{total:N0} kare" : $"{p.Frames:N0} kare";
        });
        try
        {
            var info=await _pipeline.RunAsync(job,reporter,cts.Token);
            _result=Path.GetFullPath(job.Output); OpenResult.IsEnabled=true; OpenResult.Visibility=Visibility.Visible;
            Progress.IsIndeterminate=false; Progress.Value=100; PercentText.Text="100%";
            Status.Text=$"Tamamlandı · {info.Width}×{info.Height} · {info.Fps:0.##} FPS";
            Details.Text=_result; Details.Visibility=Visibility.Visible;
        }
        catch(OperationCanceledException) {Status.Text="İptal edildi. Kaynak video değişmedi."; Progress.IsIndeterminate=false;}
        catch(Exception ex) when (cts.IsCancellationRequested) {Status.Text="İptal edildi. Kaynak video değişmedi."; Progress.IsIndeterminate=false; Debug.WriteLine(ex);}
        catch(Exception ex) {Status.Text="İşlem tamamlanamadı."; Details.Text=ex.Message; Details.Visibility=Visibility.Visible; Progress.IsIndeterminate=false;}
        finally
        {
            _timer.Stop(); _watch.Stop(); Elapsed.Text="Geçen süre: "+_watch.Elapsed.ToString(@"hh\:mm\:ss");
            _active=null; InputPanel.IsEnabled=true; ToolsPanel.IsEnabled=true; SettingsButton.IsEnabled=true; RunButton.IsEnabled=true; CancelButton.IsEnabled=false;
            if (_closeWhenDone) Close();
        }
    }
    private void Cancel(object sender, RoutedEventArgs e) { if(_active!=null) {Status.Text="İptal ediliyor…";CancelButton.IsEnabled=false;_active.Cancel();} }
    private void OpenOutput(object sender, RoutedEventArgs e)
    {
        if (_result == null || !File.Exists(_result)) return;
        try { Process.Start(new ProcessStartInfo { FileName=Path.GetDirectoryName(_result)!,UseShellExecute=true }); }
        catch(Exception ex) {Details.Text=ex.Message; Details.Visibility=Visibility.Visible;}
    }
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if(_active==null) {SaveSettings(); return;}
        e.Cancel=true;
        if(_closeWhenDone) return;
        if(MessageBox.Show(this,"Video işlemi iptal edilsin mi?","Video Enhancer Local",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
        { _closeWhenDone=true; CancelButton.IsEnabled=false; Status.Text="İptal ediliyor…"; _active.Cancel(); }
    }
}

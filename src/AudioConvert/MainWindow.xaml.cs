#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace AudioConvert;

public partial class MainWindow : Window
{
    sealed class Item
    {
        public string Path = "";
        public ProbeInfo Probe = new();
        public string Status = "等待";       // 等待/转换中/完成/失败
        public double Progress;
        public Border Row = null!;
        public TextBlock StatusText = null!;
        public Border StatusPill = null!;
        public Border ProgressBar = null!;
        public TextBlock MetaText = null!;
    }

    sealed class Settings
    {
        public string FormatId = "mp3";
        public string Quality = "auto";      // auto 或具体值
        public int SampleRate;
        public int Channels;
        public string OutputDir = "";        // 空 = 软件目录\输出
        public bool OutputSameDir;
        public bool KeepCover = true;
        public bool UniqueName = true;
        public bool OpenAfter;
    }

    readonly List<Item> _items = new();
    readonly Dictionary<string, Border> _formatCards = new();
    Settings _settings = new();
    AudioFormat _format = Formats.All[0];
    bool _converting;
    CancellationTokenSource? _cts;
    bool _loading = true;

    static string ExeDir => AppContext.BaseDirectory;
    string DefaultOutputDir => Path.Combine(ExeDir, "输出");
    string OutputDir => string.IsNullOrWhiteSpace(_settings.OutputDir)
        ? DefaultOutputDir : _settings.OutputDir;

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
        BuildFormatCards();
        BuildStaticCombos();
        SelectFormat(Formats.ById(_settings.FormatId), animate: false);
        ApplySettingsToUi();
        _loading = false;
        UpdateSummary();
        Log(FfmpegLocator.Ffmpeg != null
            ? "转换引擎就绪:" + FfmpegLocator.Ffmpeg
            : "警告:找不到 ffmpeg,请确认 tools\\ffmpeg 文件夹完整");
        Loaded += (_, _) =>
        {
            var sb = new Storyboard();
            sb.Children.Add(MakeAnim(Root, "Opacity", 0, 1, 420));
            sb.Children.Add(MakeAnim(Root, "RenderTransform.Y", 14, 0, 420, easeOut: true));
            sb.Begin();
            StartDropIconFloat();
        };
        DragEnter += OnDragEnter;
        DragOver += OnDragEnter;
        DragLeave += (_, _) => DropOverlay.Visibility = Visibility.Collapsed;
        Drop += OnDrop;
        KeyDown += OnKeyDown;
        SizeChanged += (_, _) => UpdateOverallBar(_lastOverall);
    }

    // ---------- 动画小工具 ----------
    static DoubleAnimation MakeAnim(DependencyObject target, string prop,
        double from, double to, int ms, bool easeOut = false)
    {
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms));
        if (easeOut) a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, new PropertyPath(prop));
        return a;
    }

    static void Animate(FrameworkElement el, string prop, double to, int ms, bool easeOut = true)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
        if (easeOut) a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
        el.BeginAnimation(
            prop == "Opacity" ? UIElement.OpacityProperty : null, a);
    }

    void StartDropIconFloat()
    {
        var a = new DoubleAnimation(0, -7, TimeSpan.FromMilliseconds(1400))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        DropIcon.RenderTransform.BeginAnimation(TranslateTransform.YProperty, a);
    }

    static void PopIn(FrameworkElement el, int delayMs = 0)
    {
        el.Opacity = 0;
        var tg = new TransformGroup();
        tg.Children.Add(new ScaleTransform(0.96, 0.96));
        tg.Children.Add(new TranslateTransform(0, 10));
        el.RenderTransform = tg;
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        var sb = new Storyboard { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
        sb.Children.Add(MakeAnim(el, "Opacity", 0, 1, 300));
        sb.Children.Add(MakeAnim(el, "RenderTransform.Children[0].ScaleX", 0.96, 1, 300, true));
        sb.Children.Add(MakeAnim(el, "RenderTransform.Children[0].ScaleY", 0.96, 1, 300, true));
        sb.Children.Add(MakeAnim(el, "RenderTransform.Children[1].Y", 10, 0, 300, true));
        sb.Begin();
    }

    static void HoverLift(Border card, bool selected)
    {
        card.MouseEnter += (_, _) =>
        {
            if (card.RenderTransform is TransformGroup tg &&
                tg.Children[0] is ScaleTransform st)
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(1.03, TimeSpan.FromMilliseconds(140)));
                st.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(1.03, TimeSpan.FromMilliseconds(140)));
            }
        };
        card.MouseLeave += (_, _) =>
        {
            if (card.RenderTransform is TransformGroup tg &&
                tg.Children[0] is ScaleTransform st)
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
                st.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
            }
        };
    }

    // ---------- 格式卡片 ----------
    void BuildFormatCards()
    {
        foreach (var f in Formats.All)
        {
            var name = new TextBlock
            {
                Text = f.Name, FontSize = 13.5, FontWeight = FontWeights.Bold,
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center
            };
            var tag = new TextBlock
            {
                Text = "." + f.Ext + " · " + f.Tag, FontSize = 9.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0xA7, 0xB0, 0xC4)),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0)
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(name);
            stack.Children.Add(tag);
            var check = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                Background = (Brush)FindResource("AccentGrad"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -7, -7, 0), Opacity = 0,
                Child = new TextBlock
                {
                    Text = "✓", FontSize = 11, Foreground = Brushes.White, FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            var grid = new Grid();
            grid.Children.Add(stack);
            grid.Children.Add(check);
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x21, 0x30)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x49)),
                BorderThickness = new Thickness(1.4),
                Margin = new Thickness(0, 0, 8, 7), Padding = new Thickness(4, 8, 4, 8),
                Cursor = Cursors.Hand, Child = grid, Tag = f,
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform(1, 1));
            tg.Children.Add(new TranslateTransform());
            card.RenderTransform = tg;
            HoverLift(card, false);
            card.MouseLeftButtonDown += (_, _) =>
            {
                if (_converting) return;
                SelectFormat(f, animate: true);
                // 点击回弹
                if (card.RenderTransform is TransformGroup g && g.Children[0] is ScaleTransform st)
                {
                    var a = new DoubleAnimationUsingKeyFrames();
                    a.KeyFrames.Add(new EasingDoubleKeyFrame(0.94, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
                    a.KeyFrames.Add(new EasingDoubleKeyFrame(1.03, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, a.Clone());
                }
            };
            _formatCards[f.Id] = card;
            FormatGrid.Children.Add(card);
        }
    }

    void SelectFormat(AudioFormat f, bool animate)
    {
        _format = f;
        foreach (var (id, card) in _formatCards)
        {
            bool sel = id == f.Id;
            card.Background = new SolidColorBrush(sel
                ? Color.FromRgb(0x2B, 0x2A, 0x4E) : Color.FromRgb(0x1C, 0x21, 0x30));
            card.BorderBrush = sel
                ? (Brush)FindResource("AccentBrush")
                : new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x49));
            card.BorderThickness = new Thickness(sel ? 1.8 : 1.4);
            if (card.Child is Grid g && g.Children[1] is Border check)
            {
                if (animate)
                    check.BeginAnimation(OpacityProperty,
                        new DoubleAnimation(sel ? 1 : 0, TimeSpan.FromMilliseconds(180)));
                else check.Opacity = sel ? 1 : 0;
            }
            card.Effect = sel
                ? new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(0x7C, 0x6C, 0xF8),
                    BlurRadius = 14, ShadowDepth = 0, Opacity = 0.5
                }
                : null;
        }
        RebuildQualityCombo();
        if (!_loading) { _settings.FormatId = f.Id; SaveSettings(); }
        UpdateQualityHint();
    }

    // ---------- 下拉框 ----------
    void BuildStaticCombos()
    {
        RateCombo.ItemsSource = new[]
        {
            "自动(保持原样)", "48000 Hz", "44100 Hz", "96000 Hz", "192000 Hz", "22050 Hz"
        };
        RateCombo.SelectedIndex = 0;
        ChannelCombo.ItemsSource = new[] { "自动(保持原样)", "立体声", "单声道" };
        ChannelCombo.SelectedIndex = 0;
        RateCombo.SelectionChanged += (_, _) => { if (!_loading) { _settings.SampleRate = SelectedRate(); SaveSettings(); } };
        ChannelCombo.SelectionChanged += (_, _) => { if (!_loading) { _settings.Channels = SelectedChannels(); SaveSettings(); } };
        QualityCombo.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.Quality = SelectedQualityValue();
            SaveSettings();
            UpdateQualityHint();
        };
        OutModeFolder.Checked += (_, _) => OnOutModeChanged();
        OutModeSame.Checked += (_, _) => OnOutModeChanged();
        KeepCoverCheck.Checked += (_, _) => SaveToggles();
        KeepCoverCheck.Unchecked += (_, _) => SaveToggles();
        UniqueNameCheck.Checked += (_, _) => SaveToggles();
        UniqueNameCheck.Unchecked += (_, _) => SaveToggles();
        OpenAfterCheck.Checked += (_, _) => SaveToggles();
        OpenAfterCheck.Unchecked += (_, _) => SaveToggles();
    }

    void SaveToggles()
    {
        if (_loading) return;
        _settings.KeepCover = KeepCoverCheck.IsChecked == true;
        _settings.UniqueName = UniqueNameCheck.IsChecked == true;
        _settings.OpenAfter = OpenAfterCheck.IsChecked == true;
        SaveSettings();
    }

    void OnOutModeChanged()
    {
        bool same = OutModeSame.IsChecked == true;
        BrowseOutBtn.IsEnabled = !same;
        OutPathText.Text = same ? "输出到每个源文件所在目录" : OutputDir;
        if (!_loading) { _settings.OutputSameDir = same; SaveSettings(); }
    }

    List<(string Label, string Value)> QualityOptions()
    {
        var list = new List<(string, string)>();
        switch (_format.QualityKind)
        {
            case "bitrate":
            {
                list.Add(("自动匹配源文件(推荐)", "auto"));
                var steps = new[] { 640, 448, 320, 256, 192, 160, 128, 96, 64 };
                foreach (var k in steps)
                {
                    if (_format.MaxBitrateKbps > 0 && k > _format.MaxBitrateKbps) continue;
                    if (_format.Id != "ac3" && k > 320) continue;
                    string word = k >= 320 ? "最高音质" : k >= 256 ? "高音质"
                        : k >= 192 ? "标准音质" : k >= 128 ? "一般音质" : "省空间";
                    list.Add(($"{k} kbps · {word}", k.ToString()));
                }
                break;
            }
            case "bitdepth":
                list.Add(("自动匹配源文件(推荐)", "auto"));
                list.Add(("16 位 · CD 音质", "16"));
                list.Add(("24 位 · 高解析", "24"));
                list.Add(("32 位 · 录音室", "32"));
                break;
            case "compression":
                list.Add(("自动匹配源文件(推荐)", "auto"));
                list.Add(("标准压缩 · 速度快", "std"));
                list.Add(("最高压缩 · 文件最小", "max"));
                break;
            default:
                list.Add(("自动匹配源文件", "auto"));
                break;
        }
        return list;
    }

    void RebuildQualityCombo()
    {
        var opts = QualityOptions();
        QualityCombo.ItemsSource = opts.Select(o => o.Label).ToList();
        int idx = opts.FindIndex(o => o.Value == _settings.Quality);
        QualityCombo.SelectedIndex = idx >= 0 ? idx : 0;
        QualityCombo.IsEnabled = opts.Count > 1;
    }

    string SelectedQualityValue()
    {
        var opts = QualityOptions();
        int i = QualityCombo.SelectedIndex;
        return i >= 0 && i < opts.Count ? opts[i].Value : "auto";
    }

    int SelectedRate() => RateCombo.SelectedIndex switch
    {
        1 => 48000, 2 => 44100, 3 => 96000, 4 => 192000, 5 => 22050, _ => 0
    };

    int SelectedChannels() => ChannelCombo.SelectedIndex switch
    {
        1 => 2, 2 => 1, _ => 0
    };

    ConvertOptions BaseOptions() => new()
    {
        Format = _format,
        SampleRate = SelectedRate(),
        Channels = SelectedChannels(),
        KeepCoverAndTags = KeepCoverCheck.IsChecked == true,
    };

    ConvertOptions EffectiveOptions(Item item, out string desc)
    {
        var baseOpt = BaseOptions();
        var q = SelectedQualityValue();
        if (q == "auto")
            return Converter.AutoMatch(baseOpt, item.Probe, out desc);
        desc = "";
        switch (_format.QualityKind)
        {
            case "bitrate": baseOpt.BitrateKbps = int.Parse(q); desc = q + " kbps"; break;
            case "bitdepth": baseOpt.BitDepth = int.Parse(q); desc = q + " 位"; break;
            case "compression": baseOpt.MaxCompression = q == "max"; desc = q == "max" ? "最高压缩" : "标准压缩"; break;
        }
        return baseOpt;
    }

    void UpdateQualityHint()
    {
        if (SelectedQualityValue() != "auto")
        {
            QualityHint.Text = "手动指定,所有文件统一使用";
            return;
        }
        var first = _items.FirstOrDefault(i => i.Probe.Ok);
        if (first == null)
        {
            QualityHint.Text = "加入文件后按源文件码率/位深自动匹配,不虚胖不降质";
            return;
        }
        Converter.AutoMatch(BaseOptions(), first.Probe, out var desc);
        QualityHint.Text = _items.Count > 1
            ? $"自动匹配:{desc}(批量时每个文件各自匹配)"
            : $"自动匹配:{desc}";
    }

    // ---------- 文件添加 ----------
    void OnDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            if (DropOverlay.Visibility != Visibility.Visible)
            {
                DropOverlay.Visibility = Visibility.Visible;
                DropOverlay.Opacity = 0;
                DropOverlay.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
            }
        }
        else e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            AddPaths(paths);
    }

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control &&
            Clipboard.ContainsFileDropList())
        {
            var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
            AddPaths(files);
        }
    }

    void AddFilesBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = "选择音频文件",
            Filter = "音频文件|*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.aiff;*.aif;*.amr;*.ac3;*.ape;*.wv;*.mka;*.dsf|" +
                     "视频文件(提取音轨)|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.flv;*.ts;*.wmv|" +
                     "所有文件|*.*"
        };
        if (dlg.ShowDialog() == true) AddPaths(dlg.FileNames);
    }

    void AddFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        // net48 无 OpenFolderDialog（.NET 8 新增），用 WinForms 文件夹选择框
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        { Description = "选择包含音频的文件夹", ShowNewFolderButton = true };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            AddPaths(new[] { dlg.SelectedPath });
    }

    async void AddPaths(IEnumerable<string> paths)
    {
        var files = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                try
                {
                    files.AddRange(Directory.EnumerateFiles(p, "*.*", SearchOption.AllDirectories)
                        .Where(f => Formats.InputExts.Contains(Path.GetExtension(f))));
                }
                catch (Exception ex) { Log("读取文件夹失败:" + ex.Message); }
            }
            else if (File.Exists(p)) files.Add(p);
        }
        var existing = new HashSet<string>(_items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        var fresh = files.Where(f => !existing.Contains(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (fresh.Count == 0)
        {
            if (files.Count > 0) Log("这些文件已经在列表里了");
            return;
        }
        int delay = 0;
        foreach (var file in fresh)
        {
            var item = new Item { Path = file };
            BuildRow(item);
            _items.Add(item);
            PopIn(item.Row, Math.Min(delay, 400));
            delay += 55;
        }
        RefreshListVisibility();
        UpdateSummary();
        // 逐个探针
        foreach (var item in _items.Where(i => !i.Probe.Ok && i.Status == "等待").ToList())
        {
            item.Probe = await Converter.ProbeAsync(item.Path);
            UpdateRowMeta(item);
            if (!item.Probe.Ok) SetStatus(item, "失败", item.Probe.Error);
        }
        UpdateSummary();
        UpdateQualityHint();
    }

    static Color BadgeColor(string ext) => ext.ToLowerInvariant() switch
    {
        ".mp3" => Color.FromRgb(0xE8, 0x5D, 0x75),
        ".wav" => Color.FromRgb(0x38, 0xB6, 0xE8),
        ".flac" => Color.FromRgb(0x2E, 0xC4, 0x8F),
        ".m4a" or ".aac" => Color.FromRgb(0xF5, 0x9E, 0x42),
        ".ogg" or ".opus" => Color.FromRgb(0x9B, 0x7E, 0xDE),
        ".wma" => Color.FromRgb(0x4C, 0x8D, 0xF5),
        _ => Color.FromRgb(0x7C, 0x6C, 0xF8),
    };

    void BuildRow(Item item)
    {
        var ext = Path.GetExtension(item.Path);
        var badge = new Border
        {
            Width = 52, Height = 40, CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(BadgeColor(ext)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = ext.TrimStart('.').ToUpperInvariant(),
                FontSize = ext.Length > 5 ? 10 : 12, FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var name = new TextBlock
        {
            Text = Path.GetFileName(item.Path), FontSize = 13.5, FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        item.MetaText = new TextBlock
        {
            Text = "读取信息中…", FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA7, 0xB0, 0xC4)),
            Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
        };
        var info = new StackPanel { Margin = new Thickness(13, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(name);
        info.Children.Add(item.MetaText);

        item.StatusText = new TextBlock
        {
            Text = "等待", FontSize = 11.5, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD2, 0xE6)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        item.StatusPill = new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 4, 10, 4),
            Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x49)),
            VerticalAlignment = VerticalAlignment.Center, Child = item.StatusText,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1)
        };
        var removeBtn = new Button
        {
            Content = "✕", FontSize = 12, Width = 30, Height = 30,
            Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(0),
            Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "移除"
        };
        removeBtn.Click += (_, _) => RemoveItem(item);

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(badge, 0); Grid.SetColumn(info, 1);
        Grid.SetColumn(item.StatusPill, 2); Grid.SetColumn(removeBtn, 3);
        top.Children.Add(badge); top.Children.Add(info);
        top.Children.Add(item.StatusPill); top.Children.Add(removeBtn);

        var track = new Border
        {
            Height = 5, CornerRadius = new CornerRadius(2.5),
            Background = new SolidColorBrush(Color.FromRgb(0x22, 0x29, 0x40)),
            Margin = new Thickness(0, 10, 0, 0), ClipToBounds = true
        };
        item.ProgressBar = new Border
        {
            CornerRadius = new CornerRadius(2.5),
            Background = (Brush)FindResource("AccentGrad"),
            HorizontalAlignment = HorizontalAlignment.Left, Width = 0
        };
        track.Child = item.ProgressBar;

        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(track);

        item.Row = new Border
        {
            CornerRadius = new CornerRadius(13),
            Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x21, 0x30)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x49)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(13, 11, 13, 11),
            Margin = new Thickness(0, 0, 0, 9),
            Child = stack,
            ToolTip = item.Path + "\n双击打开所在文件夹"
        };
        item.Row.MouseEnter += (_, _) =>
            item.Row.BorderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0x46, 0x70));
        item.Row.MouseLeave += (_, _) =>
            item.Row.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x49));
        item.Row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                try { Process.Start("explorer.exe", $"/select,\"{item.Path}\""); } catch { }
            }
        };
        FileList.Children.Add(item.Row);
    }

    void UpdateRowMeta(Item item)
    {
        var p = item.Probe;
        if (!p.Ok) { item.MetaText.Text = p.Error; return; }
        var parts = new List<string>();
        if (p.DurationSec > 0) parts.Add(FormatDuration(p.DurationSec));
        if (p.BitRateKbps > 0) parts.Add(p.BitRateKbps + " kbps");
        if (p.BitsPerSample > 0 && Converter.IsLosslessSource(p)) parts.Add(p.BitsPerSample + " 位");
        if (p.SampleRate > 0) parts.Add((p.SampleRate / 1000.0).ToString("0.#") + " kHz");
        if (p.Channels > 0) parts.Add(p.Channels == 1 ? "单声道" : p.Channels == 2 ? "立体声" : p.Channels + " 声道");
        try { parts.Add(FormatSize(new FileInfo(item.Path).Length)); } catch { }
        if (p.HasCover) parts.Add("有封面");
        item.MetaText.Text = string.Join(" · ", parts);
    }

    static string FormatDuration(double sec)
    {
        var t = TimeSpan.FromSeconds(sec);
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    static string FormatSize(long bytes) => bytes switch
    {
        >= 1 << 30 => (bytes / 1073741824.0).ToString("0.00") + " GB",
        >= 1 << 20 => (bytes / 1048576.0).ToString("0.0") + " MB",
        >= 1 << 10 => (bytes / 1024.0).ToString("0") + " KB",
        _ => bytes + " B"
    };

    void SetStatus(Item item, string status, string? detail = null)
    {
        item.Status = status;
        item.StatusText.Text = detail != null && status == "失败" ? "失败" : status;
        var (bg, fg) = status switch
        {
            "完成" => (Color.FromRgb(0x14, 0x3D, 0x2E), Color.FromRgb(0x4A, 0xDE, 0x9B)),
            "失败" => (Color.FromRgb(0x45, 0x1E, 0x28), Color.FromRgb(0xFB, 0x8A, 0x9B)),
            "转换中" => (Color.FromRgb(0x2B, 0x2A, 0x4E), Color.FromRgb(0xB9, 0xAF, 0xFF)),
            _ => (Color.FromRgb(0x2A, 0x31, 0x49), Color.FromRgb(0xC9, 0xD2, 0xE6)),
        };
        item.StatusPill.Background = new SolidColorBrush(bg);
        item.StatusText.Foreground = new SolidColorBrush(fg);
        if (status is "完成" or "失败")
        {
            // 状态丸弹一下
            if (item.StatusPill.RenderTransform is ScaleTransform st)
            {
                var a = new DoubleAnimationUsingKeyFrames();
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1.22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
                st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, a.Clone());
            }
            if (detail != null) item.MetaText.Text = detail;
        }
    }

    void SetItemProgress(Item item, double frac)
    {
        item.Progress = frac;
        double trackW = Math.Max(0, item.Row.ActualWidth - 26);
        var a = new DoubleAnimation(trackW * frac, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        item.ProgressBar.BeginAnimation(WidthProperty, a);
        if (item.Status == "转换中")
            item.StatusText.Text = $"转换中 {(int)(frac * 100)}%";
    }

    void RemoveItem(Item item)
    {
        if (_converting && item.Status == "转换中") return;
        _items.Remove(item);
        var row = item.Row;
        row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        var timer = new System.Windows.Threading.DispatcherTimer
        { Interval = TimeSpan.FromMilliseconds(210) };
        timer.Tick += (_, _) => { timer.Stop(); FileList.Children.Remove(row); };
        timer.Start();
        RefreshListVisibility();
        UpdateSummary();
        UpdateQualityHint();
    }

    void RefreshListVisibility()
    {
        bool has = _items.Count > 0;
        EmptyZone.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        ListScroll.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
    }

    void UpdateSummary()
    {
        int n = _items.Count;
        int done = _items.Count(i => i.Status == "完成");
        double totalDur = _items.Where(i => i.Probe.Ok).Sum(i => i.Probe.DurationSec);
        FileCountText.Text = n == 0 ? "待转换文件" : $"待转换文件({n})";
        SummaryText.Text = n == 0
            ? "还没有文件"
            : $"共 {n} 个 · 总时长 {FormatDuration(totalDur)}" + (done > 0 ? $" · 已完成 {done}" : "");
        ConvertBtn.IsEnabled = _converting || _items.Any(i => i.Probe.Ok && i.Status != "完成");
        if (!_converting)
            ConvertBtn.Content = n == 0 ? "开始转换" : $"开始转换({n} 个 → {_format.Name})";
    }

    void ClearBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_converting) return;
        foreach (var item in _items.ToList()) FileList.Children.Remove(item.Row);
        _items.Clear();
        RefreshListVisibility();
        UpdateSummary();
        UpdateQualityHint();
    }

    void RemoveDoneBtn_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items.Where(i => i.Status == "完成").ToList())
            RemoveItem(item);
    }

    // ---------- 输出位置 ----------
    void BrowseOutBtn_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择输出文件夹",
            ShowNewFolderButton = true,
            SelectedPath = Directory.Exists(OutputDir) ? OutputDir : "",
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _settings.OutputDir = dlg.SelectedPath;
            SaveSettings();
            OnOutModeChanged();
        }
    }

    void OpenOutBtn_Click(object sender, RoutedEventArgs e)
    {
        var dir = OutModeSame.IsChecked == true && _items.Count > 0
            ? Path.GetDirectoryName(_items[0].Path)!
            : OutputDir;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start("explorer.exe", $"\"{dir}\"");
        }
        catch (Exception ex) { Log("打开文件夹失败:" + ex.Message); }
    }

    string ResolveOutputPath(Item item)
    {
        var dir = OutModeSame.IsChecked == true
            ? Path.GetDirectoryName(Path.GetFullPath(item.Path))!
            : OutputDir;
        var name = Path.GetFileNameWithoutExtension(item.Path);
        var candidate = Path.Combine(dir, name + "." + _format.Ext);
        bool sameAsInput = string.Equals(Path.GetFullPath(candidate),
            Path.GetFullPath(item.Path), StringComparison.OrdinalIgnoreCase);
        if (!sameAsInput && (UniqueNameCheck.IsChecked != true || !File.Exists(candidate)))
            return candidate;
        for (int i = 1; ; i++)
        {
            candidate = Path.Combine(dir, $"{name} ({i}).{_format.Ext}");
            if (!File.Exists(candidate) &&
                !string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(item.Path),
                    StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
    }

    // ---------- 转换 ----------
    double _lastOverall;
    void UpdateOverallBar(double frac)
    {
        _lastOverall = frac;
        var parent = (FrameworkElement)OverallBar.Parent;
        double w = Math.Max(0, parent.ActualWidth) * Compat.Clamp(frac, 0, 1);
        OverallBar.BeginAnimation(WidthProperty,
            new DoubleAnimation(w, TimeSpan.FromMilliseconds(240))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    async void ConvertBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_converting)
        {
            _cts?.Cancel();
            ConvertBtn.Content = "正在取消…";
            ConvertBtn.IsEnabled = false;
            return;
        }
        var queue = _items.Where(i => i.Probe.Ok && i.Status != "完成").ToList();
        if (queue.Count == 0) return;
        if (FfmpegLocator.Ffmpeg == null)
        {
            Log("找不到 ffmpeg,无法转换。请确认 tools\\ffmpeg 文件夹完整。");
            LogExpander.IsExpanded = true;
            return;
        }
        _converting = true;
        _cts = new CancellationTokenSource();
        SettingsPanel.IsEnabled = false;
        ConvertBtn.Content = "取消转换";
        ConvertBtn.IsEnabled = true;
        int ok = 0, fail = 0;
        Log($"开始转换 {queue.Count} 个文件 → {_format.Name}");
        try
        {
            for (int idx = 0; idx < queue.Count; idx++)
            {
                var item = queue[idx];
                if (_cts.IsCancellationRequested) break;
                SetStatus(item, "转换中");
                SetItemProgress(item, 0);
                var opt = EffectiveOptions(item, out var desc);
                var output = ResolveOutputPath(item);
                Log($"{Path.GetFileName(item.Path)} → {Path.GetFileName(output)}({desc})");
                var progress = new Progress<double>(frac =>
                {
                    SetItemProgress(item, frac);
                    UpdateOverallBar((idx + frac) / queue.Count);
                    OverallText.Text = $"{idx + 1} / {queue.Count} · {(int)((idx + frac) / queue.Count * 100)}%";
                });
                var result = await Converter.ConvertAsync(item.Path, output, opt, item.Probe,
                    progress, Log, _cts.Token);
                foreach (var note in result.Notes) Log("  " + note);
                if (result.Ok)
                {
                    ok++;
                    SetItemProgress(item, 1);
                    var size = "";
                    try { size = " · " + FormatSize(new FileInfo(output).Length); } catch { }
                    SetStatus(item, "完成");
                    item.MetaText.Text = $"已输出 {Path.GetFileName(output)}{size}";
                    Log($"  完成{size}");
                }
                else if (_cts.IsCancellationRequested)
                {
                    SetStatus(item, "等待");
                    SetItemProgress(item, 0);
                    Log("  已取消");
                    break;
                }
                else
                {
                    fail++;
                    SetStatus(item, "失败", result.Error);
                    Log("  失败:" + result.Error);
                    LogExpander.IsExpanded = true;
                }
                UpdateOverallBar((idx + 1.0) / queue.Count);
                UpdateSummary();
            }
        }
        finally
        {
            _converting = false;
            SettingsPanel.IsEnabled = true;
            OverallText.Text = _cts.IsCancellationRequested
                ? "已取消"
                : $"完成 {ok} 个" + (fail > 0 ? $",失败 {fail} 个" : "");
            Log($"转换结束:成功 {ok},失败 {fail}");
            if (ok > 0 && !_cts.IsCancellationRequested)
            {
                // 成功按钮短暂变绿
                var original = ConvertBtn.Content;
                ConvertBtn.Content = $"✓ 转换完成({ok} 个)";
                var timer = new System.Windows.Threading.DispatcherTimer
                { Interval = TimeSpan.FromMilliseconds(2200) };
                timer.Tick += (_, _) => { timer.Stop(); UpdateSummary(); };
                timer.Start();
                if (OpenAfterCheck.IsChecked == true) OpenOutBtn_Click(sender, e);
            }
            UpdateSummary();
            _cts.Dispose();
            _cts = null;
        }
    }

    // ---------- 日志 / 设置 ----------
    void Log(string msg)
    {
        Dispatcher.Invoke(() =>
        {
            LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            LogBox.ScrollToEnd();
        });
    }

    string SettingsPath => Path.Combine(ExeDir, "settings.json");

    void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                _settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings();
        }
        catch { _settings = new Settings(); }
        // 旧路径在别的电脑上不存在时回退默认,避免沿用他人路径
        if (!string.IsNullOrWhiteSpace(_settings.OutputDir) &&
            !Directory.Exists(Path.GetPathRoot(_settings.OutputDir) ?? ""))
            _settings.OutputDir = "";
    }

    void SaveSettings()
    {
        try { File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings,
            new JsonSerializerOptions { WriteIndented = true })); }
        catch { }
    }

    void ApplySettingsToUi()
    {
        RateCombo.SelectedIndex = _settings.SampleRate switch
        {
            48000 => 1, 44100 => 2, 96000 => 3, 192000 => 4, 22050 => 5, _ => 0
        };
        ChannelCombo.SelectedIndex = _settings.Channels switch { 2 => 1, 1 => 2, _ => 0 };
        OutModeSame.IsChecked = _settings.OutputSameDir;
        OutModeFolder.IsChecked = !_settings.OutputSameDir;
        KeepCoverCheck.IsChecked = _settings.KeepCover;
        UniqueNameCheck.IsChecked = _settings.UniqueName;
        OpenAfterCheck.IsChecked = _settings.OpenAfter;
        OnOutModeChanged();
    }
}

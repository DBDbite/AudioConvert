#nullable enable
using System.Diagnostics;
using System.Text.Json;
using AudioConvert;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AudioConvertLinux;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

public sealed class MainWindow : Window
{
    sealed class Item
    {
        public string Path = "";
        public ProbeInfo Probe = new();
        public string Status = "等待";
        public Border Row = null!;
        public TextBlock StatusText = null!;
        public Border StatusPill = null!;
        public Border ProgressBar = null!;
        public Border ProgressTrack = null!;
        public TextBlock MetaText = null!;
    }

    sealed class Settings
    {
        public string FormatId = "mp3";
        public string Quality = "auto";
        public int SampleRate;
        public int Channels;
        public string OutputDir = "";
        public bool OutputSameDir;
        public bool KeepCover = true;
        public bool UniqueName = true;
        public bool OpenAfter;
    }

    static readonly Color Bg = Color.Parse("#0D0F16");
    static readonly Color Panel = Color.Parse("#161A26");
    static readonly Color Panel2 = Color.Parse("#1C2130");
    static readonly Color BorderC = Color.Parse("#2A3149");
    static readonly Color Muted = Color.Parse("#A7B0C4");
    static readonly Color Accent = Color.Parse("#7C6CF8");

    static SolidColorBrush Brush(Color c) => new(c);
    static LinearGradientBrush AccentGrad() => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#6366F1"), 0),
            new GradientStop(Color.Parse("#A855F7"), 0.55),
            new GradientStop(Color.Parse("#06B6D4"), 1),
        }
    };

    readonly List<Item> _items = new();
    readonly Dictionary<string, Border> _formatCards = new();
    Settings _settings = new();
    AudioFormat _format = Formats.All[0];
    bool _converting;
    CancellationTokenSource? _cts;
    bool _loading = true;
    double _lastOverall;

    StackPanel _fileList = null!;
    Border _emptyZone = null!;
    ScrollViewer _listScroll = null!;
    TextBlock _fileCount = null!, _summary = null!, _qualityHint = null!, _outPath = null!, _overallText = null!;
    ComboBox _qualityCombo = null!, _rateCombo = null!, _channelCombo = null!;
    Button _convertBtn = null!, _browseBtn = null!;
    Border _overallBar = null!, _overallTrack = null!, _dropOverlay = null!;
    TextBox _logBox = null!;
    ToggleSwitch _keepCover = null!, _uniqueName = null!, _openAfter = null!;
    RadioButton _outModeFolder = null!, _outModeSame = null!;
    StackPanel _settingsPanel = null!;
    UniformGrid _formatGrid = null!;

    string DefaultOutputDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "音频转换输出");
    string OutputDir => string.IsNullOrWhiteSpace(_settings.OutputDir)
        ? DefaultOutputDir : _settings.OutputDir;
    string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "audio-convert", "settings.json");

    public MainWindow()
    {
        Title = "音频格式转换";
        Width = 1180; Height = 860; MinWidth = 980; MinHeight = 640;
        Background = Brush(Bg);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://audio-convert/icon.png"));
            Icon = new WindowIcon(s);
        }
        catch { }
        LoadSettings();
        Content = BuildLayout();
        BuildFormatCards();
        BuildStaticCombos();
        SelectFormat(Formats.ById(_settings.FormatId));
        ApplySettingsToUi();
        _loading = false;
        UpdateSummary();
        Log(FfmpegLocator.Ffmpeg != null
            ? "转换引擎就绪:" + FfmpegLocator.Ffmpeg
            : "警告:找不到 ffmpeg,请安装:sudo apt install ffmpeg");
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => _dropOverlay.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnDrop);
        Opened += (_, _) =>
        {
            if (Content is Control root)
            {
                root.Opacity = 0;
                root.Transitions = new Transitions
                {
                    new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(420) }
                };
                Dispatcher.UIThread.Post(() => root.Opacity = 1);
            }
        };
        SizeChanged += (_, _) => UpdateOverallBar(_lastOverall);
    }

    // ---------- 布局 ----------
    Control BuildLayout()
    {
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(26, 20, 26, 18)
        };

        // 顶栏
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://audio-convert/icon.png"));
            titleStack.Children.Add(new Image { Source = new Bitmap(s), Width = 46, Height = 46 });
        }
        catch { }
        var titles = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "音频格式转换", FontSize = 21, FontWeight = FontWeight.Bold });
        titles.Children.Add(new TextBlock
        {
            Text = "主流格式互转 · 批量 · 码率自动匹配源文件 · 保留封面标签",
            FontSize = 12.5, Foreground = Brush(Muted), Margin = new Thickness(0, 2, 0, 0)
        });
        titleStack.Children.Add(titles);
        header.Children.Add(titleStack);
        var headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        headerRight.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(9), Background = Brush(Panel2),
            BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 5),
            Child = new TextBlock { Text = "v1.0.0 · Linux", FontSize = 12, Foreground = Brush(Muted) }
        });
        var openOut = GhostButton("打开输出文件夹");
        openOut.Margin = new Thickness(10, 0, 0, 0);
        openOut.Click += (_, _) => OpenOutputFolder();
        headerRight.Children.Add(openOut);
        Grid.SetColumn(headerRight, 1);
        header.Children.Add(headerRight);
        root.Children.Add(header);

        // 主体
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,372"),
            Margin = new Thickness(0, 16, 0, 0)
        };
        Grid.SetRow(body, 1);
        body.Children.Add(BuildFilePanel());
        var settings = BuildSettingsPanel();
        Grid.SetColumn(settings, 1);
        body.Children.Add(settings);
        root.Children.Add(body);

        // 底部
        var bottom = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(bottom, 2);
        var progGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        _overallTrack = new Border
        {
            Height = 8, CornerRadius = new CornerRadius(4), Background = Brush(Color.Parse("#222940")),
            VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true
        };
        _overallBar = new Border
        {
            CornerRadius = new CornerRadius(4), Background = AccentGrad(),
            HorizontalAlignment = HorizontalAlignment.Left, Width = 0,
            Transitions = new Transitions
            {
                new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(240) }
            }
        };
        _overallTrack.Child = _overallBar;
        progGrid.Children.Add(_overallTrack);
        _overallText = new TextBlock
        {
            Text = "", FontSize = 12.5, Foreground = Brush(Muted),
            Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_overallText, 1);
        progGrid.Children.Add(_overallText);
        bottom.Children.Add(progGrid);

        _convertBtn = new Button
        {
            Content = "开始转换", Height = 54, FontSize = 16, FontWeight = FontWeight.Bold,
            Foreground = Brushes.White, Background = AccentGrad(),
            CornerRadius = new CornerRadius(13), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsEnabled = false, Cursor = new Cursor(StandardCursorType.Hand),
            RenderTransformOrigin = RelativePoint.Center,
            Transitions = new Transitions
            {
                new TransformOperationsTransition
                {
                    Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(140)
                }
            }
        };
        _convertBtn.PointerEntered += (_, _) =>
        {
            if (_convertBtn.IsEnabled)
                _convertBtn.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1.012)");
        };
        _convertBtn.PointerExited += (_, _) =>
            _convertBtn.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
        _convertBtn.Click += async (_, _) => await OnConvertClicked();
        bottom.Children.Add(_convertBtn);

        var logExpander = new Expander
        {
            Header = "转换日志", Foreground = Brush(Muted), FontSize = 12.5,
            Background = Brush(Panel), CornerRadius = new CornerRadius(11),
            Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _logBox = new TextBox
        {
            IsReadOnly = true, Height = 110, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Background = Brush(Color.Parse("#10131C")), Foreground = Brush(Color.Parse("#B9C3D9")),
            CornerRadius = new CornerRadius(11), BorderBrush = Brush(BorderC),
            AcceptsReturn = true
        };
        logExpander.Content = _logBox;
        bottom.Children.Add(logExpander);
        root.Children.Add(bottom);

        // 拖放层
        var overlayHost = new Grid();
        overlayHost.Children.Add(root);
        _dropOverlay = new Border
        {
            Margin = new Thickness(14), CornerRadius = new CornerRadius(20),
            BorderBrush = Brush(Accent), BorderThickness = new Thickness(2.5),
            Background = Brush(Color.Parse("#2E1E2E52")), IsVisible = false, IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = "松开鼠标添加文件", FontSize = 24, FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        overlayHost.Children.Add(_dropOverlay);
        return overlayHost;
    }

    Control BuildFilePanel()
    {
        var panel = new Border
        {
            CornerRadius = new CornerRadius(16), Background = Brush(Panel),
            BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 16, 0)
        };
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(18, 15, 18, 10) };
        _fileCount = new TextBlock
        {
            Text = "待转换文件", FontSize = 14.5, FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        top.Children.Add(_fileCount);
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var addFiles = GhostButton("＋ 添加文件");
        addFiles.Click += async (_, _) => await PickFiles();
        var addFolder = GhostButton("添加文件夹");
        addFolder.Margin = new Thickness(8, 0, 0, 0);
        addFolder.Click += async (_, _) => await PickFolder();
        btns.Children.Add(addFiles);
        btns.Children.Add(addFolder);
        Grid.SetColumn(btns, 1);
        top.Children.Add(btns);
        grid.Children.Add(top);

        _emptyZone = new Border
        {
            Margin = new Thickness(18, 4, 18, 14), CornerRadius = new CornerRadius(14),
            BorderBrush = Brush(Color.Parse("#39415F")), BorderThickness = new Thickness(1.6),
            Background = Brush(Color.Parse("#12151F"))
        };
        var emptyStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        var noteIcon = new Border
        {
            Width = 76, Height = 76, CornerRadius = new CornerRadius(22),
            Background = AccentGrad(), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "♪", FontSize = 38, Foreground = Brushes.White, FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        emptyStack.Children.Add(noteIcon);
        emptyStack.Children.Add(new TextBlock
        {
            Text = "把音频文件拖到这里", FontSize = 17, FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0)
        });
        emptyStack.Children.Add(new TextBlock
        {
            Text = "MP3 · WAV · FLAC · M4A · AAC · OGG · OPUS · WMA · AIFF · ALAC · AMR · AC3",
            FontSize = 12.5, Foreground = Brush(Muted),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0)
        });
        emptyStack.Children.Add(new TextBlock
        {
            Text = "也可以拖入 MP4 / MKV 等视频,自动提取音轨",
            FontSize = 12.5, Foreground = Brush(Muted),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0)
        });
        _emptyZone.Child = emptyStack;
        Grid.SetRow(_emptyZone, 1);
        grid.Children.Add(_emptyZone);

        _fileList = new StackPanel { Margin = new Thickness(6, 2, 10, 2) };
        _listScroll = new ScrollViewer
        {
            Content = _fileList, Margin = new Thickness(12, 2, 6, 8), IsVisible = false,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        Grid.SetRow(_listScroll, 1);
        grid.Children.Add(_listScroll);

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(18, 4, 18, 14) };
        _summary = new TextBlock
        {
            Text = "还没有文件", FontSize = 12.5, Foreground = Brush(Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        footer.Children.Add(_summary);
        var footBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var removeDone = GhostButton("移除已完成");
        removeDone.Click += (_, _) =>
        {
            foreach (var i in _items.Where(i => i.Status == "完成").ToList()) RemoveItem(i);
        };
        var clear = GhostButton("清空");
        clear.Margin = new Thickness(8, 0, 0, 0);
        clear.Click += (_, _) =>
        {
            if (_converting) return;
            _items.Clear();
            _fileList.Children.Clear();
            RefreshListVisibility(); UpdateSummary(); UpdateQualityHint();
        };
        footBtns.Children.Add(removeDone);
        footBtns.Children.Add(clear);
        Grid.SetColumn(footBtns, 1);
        footer.Children.Add(footBtns);
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);

        panel.Child = grid;
        return panel;
    }

    Control BuildSettingsPanel()
    {
        var panel = new Border
        {
            CornerRadius = new CornerRadius(16), Background = Brush(Panel),
            BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1)
        };
        _settingsPanel = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };

        _settingsPanel.Children.Add(SectionLabel("输出格式"));
        _formatGrid = new UniformGrid { Columns = 4 };
        _settingsPanel.Children.Add(_formatGrid);

        _settingsPanel.Children.Add(SectionLabel("音质 / 码率", top: 13));
        _qualityCombo = DarkCombo();
        _settingsPanel.Children.Add(_qualityCombo);
        _qualityHint = new TextBlock
        {
            FontSize = 12, Foreground = Brush(Color.Parse("#8FD8C9")),
            Margin = new Thickness(2, 7, 0, 0), TextWrapping = TextWrapping.Wrap
        };
        _settingsPanel.Children.Add(_qualityHint);

        var rateGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,12,*"),
            Margin = new Thickness(0, 16, 0, 0)
        };
        var rateStack = new StackPanel();
        rateStack.Children.Add(SectionLabel("采样率"));
        _rateCombo = DarkCombo();
        rateStack.Children.Add(_rateCombo);
        rateGrid.Children.Add(rateStack);
        var chStack = new StackPanel();
        chStack.Children.Add(SectionLabel("声道"));
        _channelCombo = DarkCombo();
        chStack.Children.Add(_channelCombo);
        Grid.SetColumn(chStack, 2);
        rateGrid.Children.Add(chStack);
        _settingsPanel.Children.Add(rateGrid);

        _settingsPanel.Children.Add(SectionLabel("输出位置", top: 13));
        var segBorder = new Border
        {
            CornerRadius = new CornerRadius(11), Background = Brush(Panel2),
            BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 2)
        };
        var seg = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        _outModeFolder = new RadioButton { Content = "输出文件夹", GroupName = "OutMode", IsChecked = true, FontSize = 13.5 };
        _outModeSame = new RadioButton { Content = "原文件目录", GroupName = "OutMode", FontSize = 13.5 };
        seg.Children.Add(_outModeFolder);
        Grid.SetColumn(_outModeSame, 1);
        seg.Children.Add(_outModeSame);
        segBorder.Child = seg;
        _settingsPanel.Children.Add(segBorder);

        var pathGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(0, 10, 0, 0)
        };
        var pathBorder = new Border
        {
            CornerRadius = new CornerRadius(10), Background = Brush(Color.Parse("#12151F")),
            BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9)
        };
        _outPath = new TextBlock
        {
            FontSize = 12.5, Foreground = Brush(Muted),
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        pathBorder.Child = _outPath;
        pathGrid.Children.Add(pathBorder);
        _browseBtn = GhostButton("浏览");
        _browseBtn.Margin = new Thickness(8, 0, 0, 0);
        _browseBtn.Click += async (_, _) => await PickOutputFolder();
        Grid.SetColumn(_browseBtn, 1);
        pathGrid.Children.Add(_browseBtn);
        _settingsPanel.Children.Add(pathGrid);

        _settingsPanel.Children.Add(SwitchRow("保留封面与标签", true, out _keepCover, top: 14));
        _settingsPanel.Children.Add(SwitchRow("同名文件自动加序号", true, out _uniqueName));
        _settingsPanel.Children.Add(SwitchRow("转换完成后打开文件夹", false, out _openAfter));

        panel.Child = new ScrollViewer
        {
            Content = _settingsPanel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        return panel;
    }

    static TextBlock SectionLabel(string text, double top = 0) => new()
    {
        Text = text, FontSize = 13, FontWeight = FontWeight.Bold,
        Foreground = Brush(Color.Parse("#C9D2E6")), Margin = new Thickness(0, top, 0, 9)
    };

    static ComboBox DarkCombo() => new()
    {
        Height = 40, FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Stretch,
        CornerRadius = new CornerRadius(10), Background = Brush(Panel2),
        BorderBrush = Brush(BorderC)
    };

    static Button GhostButton(string text)
    {
        var b = new Button
        {
            Content = text, FontSize = 13.5, Foreground = Brush(Color.Parse("#E7EBF5")),
            Background = Brush(Panel2), BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(13, 7),
            Cursor = new Cursor(StandardCursorType.Hand),
            RenderTransformOrigin = RelativePoint.Center,
            Transitions = new Transitions
            {
                new TransformOperationsTransition
                {
                    Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(120)
                }
            }
        };
        b.PointerEntered += (_, _) => b.Background = Brush(Color.Parse("#252C42"));
        b.PointerExited += (_, _) => b.Background = Brush(Panel2);
        b.PointerPressed += (_, _) =>
            b.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(0.96)");
        b.PointerReleased += (_, _) =>
            b.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
        return b;
    }

    Grid SwitchRow(string text, bool on, out ToggleSwitch toggle, double top = 0)
    {
        toggle = new ToggleSwitch
        {
            IsChecked = on, OnContent = "", OffContent = "",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(0, top, 0, 8)
        };
        row.Children.Add(new TextBlock
        {
            Text = text, FontSize = 13.5, Foreground = Brush(Color.Parse("#E7EBF5")),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(toggle, 1);
        row.Children.Add(toggle);
        return row;
    }

    // ---------- 格式卡片 ----------
    void BuildFormatCards()
    {
        foreach (var f in Formats.All)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = f.Name, FontSize = 13.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            stack.Children.Add(new TextBlock
            {
                Text = "." + f.Ext + " · " + f.Tag, FontSize = 9.5, Foreground = Brush(Muted),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0)
            });
            var check = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                Background = AccentGrad(),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -7, -7, 0), Opacity = 0,
                Transitions = new Transitions
                {
                    new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) }
                },
                Child = new TextBlock
                {
                    Text = "✓", FontSize = 11, Foreground = Brushes.White, FontWeight = FontWeight.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            var grid = new Grid();
            grid.Children.Add(stack);
            grid.Children.Add(check);
            var card = new Border
            {
                CornerRadius = new CornerRadius(12), Background = Brush(Panel2),
                BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1.4),
                Margin = new Thickness(0, 0, 8, 7), Padding = new Thickness(4, 8, 4, 8),
                Cursor = new Cursor(StandardCursorType.Hand), Child = grid, Tag = f,
                RenderTransformOrigin = RelativePoint.Center,
                Transitions = new Transitions
                {
                    new TransformOperationsTransition
                    {
                        Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(140)
                    }
                }
            };
            card.PointerEntered += (_, _) =>
                card.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1.03)");
            card.PointerExited += (_, _) =>
                card.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
            card.PointerPressed += (_, _) =>
            {
                if (_converting) return;
                card.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(0.94)");
                SelectFormat(f);
                DispatcherTimer.RunOnce(() =>
                    card.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1.03)"),
                    TimeSpan.FromMilliseconds(90));
            };
            _formatCards[f.Id] = card;
            _formatGrid.Children.Add(card);
        }
    }

    void SelectFormat(AudioFormat f)
    {
        _format = f;
        foreach (var (id, card) in _formatCards)
        {
            bool sel = id == f.Id;
            card.Background = Brush(sel ? Color.Parse("#2B2A4E") : Panel2);
            card.BorderBrush = Brush(sel ? Accent : BorderC);
            card.BorderThickness = new Thickness(sel ? 1.8 : 1.4);
            card.BoxShadow = sel
                ? new BoxShadows(new BoxShadow
                {
                    Color = Color.Parse("#667C6CF8"), Blur = 14, OffsetX = 0, OffsetY = 0
                })
                : default;
            if (card.Child is Grid g && g.Children[1] is Border check)
                check.Opacity = sel ? 1 : 0;
        }
        RebuildQualityCombo();
        if (!_loading) { _settings.FormatId = f.Id; SaveSettings(); }
        UpdateQualityHint();
        UpdateSummary();
    }

    // ---------- 下拉框 ----------
    void BuildStaticCombos()
    {
        _rateCombo.ItemsSource = new[]
        {
            "自动(保持原样)", "48000 Hz", "44100 Hz", "96000 Hz", "192000 Hz", "22050 Hz"
        };
        _rateCombo.SelectedIndex = 0;
        _channelCombo.ItemsSource = new[] { "自动(保持原样)", "立体声", "单声道" };
        _channelCombo.SelectedIndex = 0;
        _rateCombo.SelectionChanged += (_, _) =>
        { if (!_loading) { _settings.SampleRate = SelectedRate(); SaveSettings(); } };
        _channelCombo.SelectionChanged += (_, _) =>
        { if (!_loading) { _settings.Channels = SelectedChannels(); SaveSettings(); } };
        _qualityCombo.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.Quality = SelectedQualityValue();
            SaveSettings();
            UpdateQualityHint();
        };
        _outModeFolder.IsCheckedChanged += (_, _) => OnOutModeChanged();
        _outModeSame.IsCheckedChanged += (_, _) => OnOutModeChanged();
        _keepCover.IsCheckedChanged += (_, _) => SaveToggles();
        _uniqueName.IsCheckedChanged += (_, _) => SaveToggles();
        _openAfter.IsCheckedChanged += (_, _) => SaveToggles();
    }

    void SaveToggles()
    {
        if (_loading) return;
        _settings.KeepCover = _keepCover.IsChecked == true;
        _settings.UniqueName = _uniqueName.IsChecked == true;
        _settings.OpenAfter = _openAfter.IsChecked == true;
        SaveSettings();
    }

    void OnOutModeChanged()
    {
        bool same = _outModeSame.IsChecked == true;
        _browseBtn.IsEnabled = !same;
        _outPath.Text = same ? "输出到每个源文件所在目录" : OutputDir;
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
                foreach (var k in new[] { 640, 448, 320, 256, 192, 160, 128, 96, 64 })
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
        _qualityCombo.ItemsSource = opts.Select(o => o.Label).ToList();
        int idx = opts.FindIndex(o => o.Value == _settings.Quality);
        _qualityCombo.SelectedIndex = idx >= 0 ? idx : 0;
        _qualityCombo.IsEnabled = opts.Count > 1;
    }

    string SelectedQualityValue()
    {
        var opts = QualityOptions();
        int i = _qualityCombo.SelectedIndex;
        return i >= 0 && i < opts.Count ? opts[i].Value : "auto";
    }

    int SelectedRate() => _rateCombo.SelectedIndex switch
    {
        1 => 48000, 2 => 44100, 3 => 96000, 4 => 192000, 5 => 22050, _ => 0
    };

    int SelectedChannels() => _channelCombo.SelectedIndex switch
    {
        1 => 2, 2 => 1, _ => 0
    };

    ConvertOptions BaseOptions() => new()
    {
        Format = _format,
        SampleRate = SelectedRate(),
        Channels = SelectedChannels(),
        KeepCoverAndTags = _keepCover.IsChecked == true,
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
            case "compression":
                baseOpt.MaxCompression = q == "max";
                desc = q == "max" ? "最高压缩" : "标准压缩";
                break;
        }
        return baseOpt;
    }

    void UpdateQualityHint()
    {
        if (SelectedQualityValue() != "auto")
        {
            _qualityHint.Text = "手动指定,所有文件统一使用";
            return;
        }
        var first = _items.FirstOrDefault(i => i.Probe.Ok);
        if (first == null)
        {
            _qualityHint.Text = "加入文件后按源文件码率/位深自动匹配,不虚胖不降质";
            return;
        }
        Converter.AutoMatch(BaseOptions(), first.Probe, out var desc);
        _qualityHint.Text = _items.Count > 1
            ? $"自动匹配:{desc}(批量时每个文件各自匹配)"
            : $"自动匹配:{desc}";
    }

    // ---------- 文件添加 ----------
    void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(DataFormats.Files)
            ? DragDropEffects.Copy : DragDropEffects.None;
        _dropOverlay.IsVisible = e.DragEffects == DragDropEffects.Copy;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        _dropOverlay.IsVisible = false;
        var files = e.Data.GetFiles();
        if (files == null) return;
        AddPaths(files.Select(f => f.Path.LocalPath));
    }

    async Task PickFiles()
    {
        var result = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择音频文件",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("音频文件")
                {
                    Patterns = new[]
                    {
                        "*.mp3", "*.wav", "*.flac", "*.m4a", "*.aac", "*.ogg", "*.opus",
                        "*.wma", "*.aiff", "*.aif", "*.amr", "*.ac3", "*.ape", "*.wv", "*.mka"
                    }
                },
                new FilePickerFileType("视频文件(提取音轨)")
                {
                    Patterns = new[] { "*.mp4", "*.mkv", "*.mov", "*.avi", "*.webm" }
                },
                FilePickerFileTypes.All
            }
        });
        if (result.Count > 0) AddPaths(result.Select(f => f.Path.LocalPath));
    }

    async Task PickFolder()
    {
        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择包含音频的文件夹", AllowMultiple = false
        });
        if (result.Count > 0) AddPaths(new[] { result[0].Path.LocalPath });
    }

    async Task PickOutputFolder()
    {
        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择输出文件夹", AllowMultiple = false
        });
        if (result.Count > 0)
        {
            _settings.OutputDir = result[0].Path.LocalPath;
            SaveSettings();
            OnOutModeChanged();
        }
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
        var fresh = files.Where(f => !existing.Contains(f))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
        foreach (var item in _items.Where(i => !i.Probe.Ok && i.Status == "等待").ToList())
        {
            item.Probe = await Converter.ProbeAsync(item.Path);
            UpdateRowMeta(item);
            if (!item.Probe.Ok) SetStatus(item, "失败", item.Probe.Error);
        }
        UpdateSummary();
        UpdateQualityHint();
    }

    static void PopIn(Control el, int delayMs)
    {
        el.Opacity = 0;
        el.RenderTransformOrigin = RelativePoint.Center;
        el.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(10px) scale(0.98)");
        el.Transitions = new Transitions
        {
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(300), Delay = TimeSpan.FromMilliseconds(delayMs) },
            new TransformOperationsTransition
            {
                Property = RenderTransformProperty,
                Duration = TimeSpan.FromMilliseconds(300),
                Delay = TimeSpan.FromMilliseconds(delayMs)
            }
        };
        Dispatcher.UIThread.Post(() =>
        {
            el.Opacity = 1;
            el.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(0px) scale(1)");
        });
    }

    static Color BadgeColor(string ext) => ext.ToLowerInvariant() switch
    {
        ".mp3" => Color.Parse("#E85D75"),
        ".wav" => Color.Parse("#38B6E8"),
        ".flac" => Color.Parse("#2EC48F"),
        ".m4a" or ".aac" => Color.Parse("#F59E42"),
        ".ogg" or ".opus" => Color.Parse("#9B7EDE"),
        ".wma" => Color.Parse("#4C8DF5"),
        _ => Accent,
    };

    void BuildRow(Item item)
    {
        var ext = Path.GetExtension(item.Path);
        var badge = new Border
        {
            Width = 52, Height = 40, CornerRadius = new CornerRadius(10),
            Background = Brush(BadgeColor(ext)), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = ext.TrimStart('.').ToUpperInvariant(),
                FontSize = ext.Length > 5 ? 10 : 12, FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var name = new TextBlock
        {
            Text = Path.GetFileName(item.Path), FontSize = 13.5, FontWeight = FontWeight.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        item.MetaText = new TextBlock
        {
            Text = "读取信息中…", FontSize = 11.5, Foreground = Brush(Muted),
            Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
        };
        var info = new StackPanel { Margin = new Thickness(13, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(name);
        info.Children.Add(item.MetaText);

        item.StatusText = new TextBlock
        {
            Text = "等待", FontSize = 11.5, FontWeight = FontWeight.Bold,
            Foreground = Brush(Color.Parse("#C9D2E6")),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        item.StatusPill = new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 4),
            Background = Brush(BorderC), VerticalAlignment = VerticalAlignment.Center,
            Child = item.StatusText, RenderTransformOrigin = RelativePoint.Center,
            Transitions = new Transitions
            {
                new TransformOperationsTransition
                {
                    Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(150)
                }
            }
        };
        var removeBtn = GhostButton("✕");
        removeBtn.Width = 30; removeBtn.Height = 30;
        removeBtn.Padding = new Thickness(0);
        removeBtn.Margin = new Thickness(9, 0, 0, 0);
        removeBtn.Click += (_, _) => RemoveItem(item);

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        top.Children.Add(badge);
        Grid.SetColumn(info, 1); top.Children.Add(info);
        Grid.SetColumn(item.StatusPill, 2); top.Children.Add(item.StatusPill);
        Grid.SetColumn(removeBtn, 3); top.Children.Add(removeBtn);

        item.ProgressTrack = new Border
        {
            Height = 5, CornerRadius = new CornerRadius(2.5),
            Background = Brush(Color.Parse("#222940")),
            Margin = new Thickness(0, 10, 0, 0), ClipToBounds = true
        };
        item.ProgressBar = new Border
        {
            CornerRadius = new CornerRadius(2.5), Background = AccentGrad(),
            HorizontalAlignment = HorizontalAlignment.Left, Width = 0,
            Transitions = new Transitions
            {
                new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(220) }
            }
        };
        item.ProgressTrack.Child = item.ProgressBar;

        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(item.ProgressTrack);

        item.Row = new Border
        {
            CornerRadius = new CornerRadius(13), Background = Brush(Panel2),
            BorderBrush = Brush(BorderC), BorderThickness = new Thickness(1),
            Padding = new Thickness(13, 11), Margin = new Thickness(0, 0, 0, 9),
            Child = stack
        };
        ToolTip.SetTip(item.Row, item.Path);
        item.Row.PointerEntered += (_, _) => item.Row.BorderBrush = Brush(Color.Parse("#3D4670"));
        item.Row.PointerExited += (_, _) => item.Row.BorderBrush = Brush(BorderC);
        _fileList.Children.Add(item.Row);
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
        item.StatusText.Text = status;
        var (bg, fg) = status switch
        {
            "完成" => (Color.Parse("#143D2E"), Color.Parse("#4ADE9B")),
            "失败" => (Color.Parse("#451E28"), Color.Parse("#FB8A9B")),
            "转换中" => (Color.Parse("#2B2A4E"), Color.Parse("#B9AFFF")),
            _ => (BorderC, Color.Parse("#C9D2E6")),
        };
        item.StatusPill.Background = Brush(bg);
        item.StatusText.Foreground = Brush(fg);
        if (status is "完成" or "失败")
        {
            item.StatusPill.RenderTransform =
                Avalonia.Media.Transformation.TransformOperations.Parse("scale(1.22)");
            DispatcherTimer.RunOnce(() =>
                item.StatusPill.RenderTransform =
                    Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)"),
                TimeSpan.FromMilliseconds(150));
            if (detail != null) item.MetaText.Text = detail;
        }
    }

    void SetItemProgress(Item item, double frac)
    {
        double trackW = Math.Max(0, item.ProgressTrack.Bounds.Width);
        item.ProgressBar.Width = trackW * frac;
        if (item.Status == "转换中")
            item.StatusText.Text = $"转换中 {(int)(frac * 100)}%";
    }

    void RemoveItem(Item item)
    {
        if (_converting && item.Status == "转换中") return;
        _items.Remove(item);
        var row = item.Row;
        row.Opacity = 0;
        DispatcherTimer.RunOnce(() => _fileList.Children.Remove(row), TimeSpan.FromMilliseconds(210));
        RefreshListVisibility();
        UpdateSummary();
        UpdateQualityHint();
    }

    void RefreshListVisibility()
    {
        bool has = _items.Count > 0;
        _emptyZone.IsVisible = !has;
        _listScroll.IsVisible = has;
    }

    void UpdateSummary()
    {
        int n = _items.Count;
        int done = _items.Count(i => i.Status == "完成");
        double totalDur = _items.Where(i => i.Probe.Ok).Sum(i => i.Probe.DurationSec);
        _fileCount.Text = n == 0 ? "待转换文件" : $"待转换文件({n})";
        _summary.Text = n == 0
            ? "还没有文件"
            : $"共 {n} 个 · 总时长 {FormatDuration(totalDur)}" + (done > 0 ? $" · 已完成 {done}" : "");
        _convertBtn.IsEnabled = _converting || _items.Any(i => i.Probe.Ok && i.Status != "完成");
        if (!_converting)
            _convertBtn.Content = n == 0 ? "开始转换" : $"开始转换({n} 个 → {_format.Name})";
    }

    void OpenOutputFolder()
    {
        var dir = _outModeSame.IsChecked == true && _items.Count > 0
            ? Path.GetDirectoryName(_items[0].Path)!
            : OutputDir;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("xdg-open", $"\"{dir}\"") { UseShellExecute = false });
        }
        catch (Exception ex) { Log("打开文件夹失败:" + ex.Message); }
    }

    string ResolveOutputPath(Item item)
    {
        var dir = _outModeSame.IsChecked == true
            ? Path.GetDirectoryName(Path.GetFullPath(item.Path))!
            : OutputDir;
        var name = Path.GetFileNameWithoutExtension(item.Path);
        var candidate = Path.Combine(dir, name + "." + _format.Ext);
        bool sameAsInput = string.Equals(Path.GetFullPath(candidate),
            Path.GetFullPath(item.Path), StringComparison.OrdinalIgnoreCase);
        if (!sameAsInput && (_uniqueName.IsChecked != true || !File.Exists(candidate)))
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

    void UpdateOverallBar(double frac)
    {
        _lastOverall = frac;
        _overallBar.Width = Math.Max(0, _overallTrack.Bounds.Width) * Math.Clamp(frac, 0, 1);
    }

    async Task OnConvertClicked()
    {
        if (_converting)
        {
            _cts?.Cancel();
            _convertBtn.Content = "正在取消…";
            _convertBtn.IsEnabled = false;
            return;
        }
        var queue = _items.Where(i => i.Probe.Ok && i.Status != "完成").ToList();
        if (queue.Count == 0) return;
        if (FfmpegLocator.Ffmpeg == null)
        {
            Log("找不到 ffmpeg,无法转换。请安装:sudo apt install ffmpeg");
            return;
        }
        _converting = true;
        _cts = new CancellationTokenSource();
        _settingsPanel.IsEnabled = false;
        _convertBtn.Content = "取消转换";
        _convertBtn.IsEnabled = true;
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
                int captured = idx;
                var progress = new Progress<double>(frac =>
                {
                    SetItemProgress(item, frac);
                    UpdateOverallBar((captured + frac) / queue.Count);
                    _overallText.Text =
                        $"{captured + 1} / {queue.Count} · {(int)((captured + frac) / queue.Count * 100)}%";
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
                }
                UpdateOverallBar((idx + 1.0) / queue.Count);
                UpdateSummary();
            }
        }
        finally
        {
            _converting = false;
            _settingsPanel.IsEnabled = true;
            _overallText.Text = _cts.IsCancellationRequested
                ? "已取消"
                : $"完成 {ok} 个" + (fail > 0 ? $",失败 {fail} 个" : "");
            Log($"转换结束:成功 {ok},失败 {fail}");
            if (ok > 0 && !_cts.IsCancellationRequested)
            {
                _convertBtn.Content = $"✓ 转换完成({ok} 个)";
                DispatcherTimer.RunOnce(UpdateSummary, TimeSpan.FromMilliseconds(2200));
                if (_openAfter.IsChecked == true) OpenOutputFolder();
            }
            UpdateSummary();
            _cts.Dispose();
            _cts = null;
        }
    }

    void Log(string msg)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _logBox.Text += $"[{DateTime.Now:HH:mm:ss}] {msg}\n";
            _logBox.CaretIndex = _logBox.Text.Length;
        });
    }

    void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                _settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings();
        }
        catch { _settings = new Settings(); }
    }

    void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    void ApplySettingsToUi()
    {
        _rateCombo.SelectedIndex = _settings.SampleRate switch
        {
            48000 => 1, 44100 => 2, 96000 => 3, 192000 => 4, 22050 => 5, _ => 0
        };
        _channelCombo.SelectedIndex = _settings.Channels switch { 2 => 1, 1 => 2, _ => 0 };
        _outModeSame.IsChecked = _settings.OutputSameDir;
        _outModeFolder.IsChecked = !_settings.OutputSameDir;
        _keepCover.IsChecked = _settings.KeepCover;
        _uniqueName.IsChecked = _settings.UniqueName;
        _openAfter.IsChecked = _settings.OpenAfter;
        OnOutModeChanged();
    }
}

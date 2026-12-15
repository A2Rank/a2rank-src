using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using Aion2Meter.Core;
using Microsoft.Win32;

namespace Aion2Meter.App;

/// <summary>Settings and records. Closing only hides it; the app keeps running on the overlay and tray.</summary>
public partial class SettingsWindow : Window
{
    private readonly Controller _controller;
    private bool _loading = true;

    public SettingsWindow(Controller controller)
    {
        _controller = controller;
        InitializeComponent();
        MakeCardsCollapsible(PageDebuff);
        var s = controller.Settings;
        AutoStart.IsChecked = s.AutoStart;
        RunAtLogin.IsChecked = s.RunAtLogin;
        AutoUpdate.IsChecked = s.AutoUpdate;
        Record.IsChecked = s.RecordPackets;
#if DEVBUILD
        if (_recordAll is null)
        {
            _recordAll = new CheckBox { Content = "(개발 빌드) 전투가 아니어도 패킷을 계속 녹화 (파일이 빨리 커집니다, 다음 측정 시작부터)", Margin = new Thickness(0, 4, 0, 0) };
            _recordAll.Click += OnChanged;
            if (Record.Parent is Panel panel) panel.Children.Insert(panel.Children.IndexOf(Record) + 1, _recordAll);
        }
        _recordAll.IsChecked = s.RecordAll;
#endif
        Keep7.IsChecked = s.NameKeepDays == 7;
        Keep30.IsChecked = s.NameKeepDays == 30;
        KeepForever.IsChecked = s.NameKeepDays is not (7 or 30);
        ShowKillList.IsChecked = s.ShowKillList;
        DockKillList.IsChecked = s.KillListDocked;
        AlwaysOnTop.IsChecked = s.AlwaysOnTop;
        OnlyWithGame.IsChecked = s.OnlyWithGame;
        MuteWhenInactive.IsChecked = s.MuteWhenInactive;
        PauseWhenHidden.IsChecked = s.PauseWhenHidden;
        HideOnGameMenu.IsChecked = s.HideOnGameMenu;
        SnapToEdges.IsChecked = s.SnapToEdges;
        PassthroughMainOnly.IsChecked = s.PassthroughMainOnly;
        ShowNextEvent.IsChecked = s.ShowNextEvent;
        ShowAbyss.IsChecked = s.ShowAbyss;
        OverlayCompact.IsChecked = s.OverlayCompact;
        AbyssInRecords.IsChecked = s.AbyssInRecords;
        (s.KillListByAbyss ? KillBasisAbyss : KillBasisRank).IsChecked = true;
        ScheduleConsent.IsChecked = s.ScheduleConsent;
        ArtifactAlert.IsChecked = s.ArtifactAlert;
        FullMode.IsChecked = !s.LightMode;
        ShowAllGoal.IsChecked = s.ShowAllGoal;
        ShowClassGoal.IsChecked = s.ShowClassGoal;
        GoalAllRank.Text = s.GoalAllRank.ToString();
        GoalClassRank.Text = s.GoalClassRank.ToString();
        GoalAllRank.IsEnabled = s.ShowAllGoal;
        GoalClassRank.IsEnabled = s.ShowClassGoal;
        ShowLive.IsChecked = s.ShowLive;
        LiveTotals.IsChecked = s.LiveTotals;
        LiveWho.IsChecked = s.LiveWho;
        LiveDealt.IsChecked = s.LiveDealt;
        LiveReceived.IsChecked = s.LiveReceived;
        LiveBars.IsChecked = s.LiveBars;
        LiveCrit.IsChecked = s.LiveCrit;
        LiveBack.IsChecked = s.LiveBack;
        LiveSmash.IsChecked = s.LiveSmash;
        LiveBlock.IsChecked = s.LiveBlock;
        LiveDodge.IsChecked = s.LiveDodge;
        LiveFront.IsChecked = s.LiveFront;
        LivePerfect.IsChecked = s.LivePerfect;
        LiveMulti.IsChecked = s.LiveMulti;
        LivePerfectBlock.IsChecked = s.LivePerfectBlock;
        LiveImmune.IsChecked = s.LiveImmune;
        LiveRegen.IsChecked = s.LiveRegen;
        ShowLiveRx(s);
        LiveRowsText.Text = s.LiveRows.ToString();
        LiveHoldSlider.Value = Math.Clamp(s.LiveHoldSeconds, 5, 300);
        LiveHoldText.Text = $"{LiveHoldSlider.Value:0}초";
        UiScaleSlider.Value = Math.Round(s.UiScale * 100);
        FontScaleSlider.Value = Math.Round(s.FontScale * 100);
        UiScaleText.Text = $"{UiScaleSlider.Value:0}%";
        FontScaleText.Text = $"{FontScaleSlider.Value:0}%";
        OpacitySlider.Value = Math.Round(s.PanelOpacity * 100);
        PassOpacitySlider.Value = Math.Round(s.PassthroughOpacity * 100);
        BossVolumeSlider.Value = s.BossVolume;
        TargetVolumeSlider.Value = s.TargetVolume;
        TargetVolumeText.Text = $"{TargetVolumeSlider.Value:0}%";
        foreach (var (code, name) in PlayerClass.All)
        {
            var box = new CheckBox { Content = name, Tag = code, Margin = new Thickness(0, 3, 16, 3) };
            box.Click += OnTargetChanged;
            TargetClassPanel.Children.Add(box);
        }
        BossVolumeText.Text = $"{BossVolumeSlider.Value:0}%";
        OpacityText.Text = $"{OpacitySlider.Value:0}%";
        PassOpacityText.Text = $"{PassOpacitySlider.Value:0}%";
        KillOpacitySlider.Value = Math.Round((s.KillListOpacity ?? s.PanelOpacity) * 100);
        KillPassOpacitySlider.Value = Math.Round((s.KillListPassthroughOpacity ?? s.PassthroughOpacity) * 100);
        KillOpacityText.Text = $"{KillOpacitySlider.Value:0}%";
        KillPassOpacityText.Text = $"{KillPassOpacitySlider.Value:0}%";
        LiveOpacitySlider.Value = Math.Round((s.LiveOpacity ?? s.KillListOpacity ?? s.PanelOpacity) * 100);
        LivePassOpacitySlider.Value = Math.Round((s.LivePassthroughOpacity ?? s.KillListPassthroughOpacity ?? s.PassthroughOpacity) * 100);
        LiveOpacityText.Text = $"{LiveOpacitySlider.Value:0}%";
        LivePassOpacityText.Text = $"{LivePassOpacitySlider.Value:0}%";
        Hotkeys.IsChecked = s.Hotkeys;
        (s.ResetMode == ResetMode.RankingReset ? ModeRanking : ModeHour).IsChecked = true;
        ThresholdText.Text = $"{s.PinThreshold}회";
        Scroll.MaxHeight = SystemParameters.WorkArea.Height - 120;
        Version.Text = $"버전 {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)} · 데이터 {Paths.Root}";
        BuildHotkeyRows();
        BuildThemeButtons();
        ShowBackground();
        ShowUpdateState(null);
        IsVisibleChanged += (_, _) => { if (IsVisible && UpdateButton.IsEnabled) ShowUpdateState(null); };
        _loading = false;
    }

    /// <summary>Button text and status line from the updater's state; <paramref name="result"/> is the last check's message.</summary>
    private void ShowUpdateState(string? result)
    {
        var updater = _controller.Updater;
        if (updater.ReadyVersion is { } ready)
        {
            UpdateButton.Content = "적용하고 다시 시작";
            UpdateStatus.Text = $"새 버전 {ready}을 내려받았습니다. (현재 {updater.Version})";
        }
        else
        {
            UpdateButton.Content = "업데이트 확인";
            UpdateStatus.Text = result ?? $"현재 버전 {updater.Version}";
        }
        NewNotesText.Visibility = updater.ReadyVersion is not null && !string.IsNullOrWhiteSpace(updater.ReadyNotes) ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.IsEnabled = updater.Installed;
        if (!updater.Installed) UpdateStatus.Text = $"현재 버전 {updater.Version} · 설치한 앱에서만 업데이트할 수 있습니다.";
    }

    private void OnShowRecords(object sender, RoutedEventArgs e) => _controller.ShowRecords();
    private void OnHelp(object sender, RoutedEventArgs e) => _controller.ShowManual();
    private void OnHelpWindows(object sender, RoutedEventArgs e) => _controller.ShowManual("구간 기록 보내기");
    private void OnHelpData(object sender, RoutedEventArgs e) => _controller.ShowManual("데이터 보내기");

    private void OnShowChanges(object sender, RoutedEventArgs e) => _controller.ShowAllChanges();

    private void OnShowNewNotes(object sender, RoutedEventArgs e) => _controller.ShowNewVersionNotes();

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        if (_controller.Updater.ReadyVersion is not null)
        {
            _controller.RestartForUpdate();
            return;
        }
        UpdateButton.IsEnabled = false;
        UpdateStatus.Text = "확인하는 중…";
        var result = await _controller.CheckUpdateAsync();
        ShowUpdateState(result);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    public void Refresh(DateTimeOffset now)
    {
        var c = _controller;
        DockKillList.IsChecked = c.Settings.KillListDocked;
        ShowKillList.IsChecked = c.Settings.ShowKillList;
        ShowLive.IsChecked = c.Settings.ShowLive;
        LiveTotals.IsChecked = c.Settings.LiveTotals;
        LiveWho.IsChecked = c.Settings.LiveWho;
        LiveDealt.IsChecked = c.Settings.LiveDealt;
        LiveReceived.IsChecked = c.Settings.LiveReceived;
        LiveBars.IsChecked = c.Settings.LiveBars;
        LiveCrit.IsChecked = c.Settings.LiveCrit;
        LiveBack.IsChecked = c.Settings.LiveBack;
        LiveSmash.IsChecked = c.Settings.LiveSmash;
        LiveBlock.IsChecked = c.Settings.LiveBlock;
        LiveDodge.IsChecked = c.Settings.LiveDodge;
        LiveFront.IsChecked = c.Settings.LiveFront;
        LivePerfect.IsChecked = c.Settings.LivePerfect;
        LiveMulti.IsChecked = c.Settings.LiveMulti;
        LivePerfectBlock.IsChecked = c.Settings.LivePerfectBlock;
        LiveImmune.IsChecked = c.Settings.LiveImmune;
        LiveRegen.IsChecked = c.Settings.LiveRegen;
        ShowLiveRx(c.Settings);
        MeasureButton.Content = c.Session.Measuring ? "측정 중지" : "측정 시작";
        CaptureStatus.Text = c.StatusText(now);
        NpcapLink.Visibility = c.CaptureProblem is not null ? Visibility.Visible : Visibility.Collapsed;
        // Sending the window records ("구간 기록") needs the game's own hours: while it is on the basis is fixed to the ranking reset.
        bool pinned = c.Settings.UploadWindows;
        (c.Settings.ResetMode == ResetMode.RankingReset ? ModeRanking : ModeHour).IsChecked = true;
        ModeHour.IsEnabled = !pinned;
        ModeNote.Text = (c.Session.RankingOffset is int o
            ? $"랭킹 초기화: 매시 {o / 60:00}분 {o % 60:00}초 (랭킹 정보 기준)"
            : "랭킹 정보를 받으면 자동으로 맞춥니다 (그 전까지 정각 기준). 게임에서 랭킹 창을 한 번 열어 주세요.")
            + (pinned ? "\n구간 기록 보내기에 동의해서 랭킹 초기화 시각으로 고정되어 있습니다." : "");
        HotkeyNote.Text = _hotkeyError ?? c.HotkeyNote;
        HotkeyRows.IsEnabled = c.Settings.Hotkeys;
        RecordFolderText.Text = c.Settings.RecordFolder is { } folder ? $"저장 중: {folder}" + (c.RecordError is { } err ? $"\n{err}" : "") : "저장하지 않음 (기본)";
        RecordOffButton.IsEnabled = c.Settings.RecordFolder is not null;
        RecordOpenButton.IsEnabled = c.Settings.RecordFolder is not null;
        RecordingFolderText.Text = "녹화 저장 위치: " + c.EffectiveRecordingFolder + (c.Settings.RecordingFolder is null ? " (기본)" : "")
            + (c.RecordingNote is { } note ? "\n" + note : "");
        RecordingDefaultButton.IsEnabled = c.Settings.RecordingFolder is not null;
        UploadWindows.IsChecked = c.Settings.UploadWindows;
        UploadStatus.Text = _forgetResult ?? c.WindowStatusText();
        ForgetButton.IsEnabled = c.Settings.InstallId is not null;
        RefreshTarget();
        RefreshDebuff();
        RefreshBoss(now);
    }


    private static readonly string[] Pages = ["PageMeasure", "PageScreen", "PageWindows", "PageBoss", "PageDebuff", "PageData", "PageInfo"];

    /// <summary>A category tab was picked: only its page is shown.</summary>
    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string page }) return;
        foreach (var name in Pages)
            if (FindName(name) is StackPanel panel) panel.Visibility = name == page ? Visibility.Visible : Visibility.Collapsed;
        Scroll?.ScrollToTop();
    }

    /// <summary>Only digits can be typed into the goal rank boxes.</summary>
    private void OnDigitsOnly(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    /// <summary>A goal rank was typed (0 or empty: not shown); kept at once, up to 10,000.</summary>
    private void OnGoalChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        static int Rank(TextBox box) => int.TryParse(box.Text, out int n) ? Math.Clamp(n, 0, 10_000) : 0;
        var s = _controller.Settings;
        (s.GoalAllRank, s.GoalClassRank) = (Rank(GoalAllRank), Rank(GoalClassRank));
        _controller.SettingsChanged();
    }

    private static bool _consentAsked;

    private void OnScheduleConsent(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.SetScheduleConsent(ScheduleConsent.IsChecked == true);
    }

    /// <summary>A switch that uses the 아티쟁/나흐마 times was just turned on: once per run, ask whether the week's default times may be fetched from the server.</summary>
    private void AskScheduleConsent()
    {
        if (_consentAsked || _controller.Settings.ScheduleConsent) return;
        _consentAsked = true;
        var answer = MessageBox.Show(this,
            "서버에서 이번 주 아티쟁·나흐마 기본 시각표를 받아 올까요?\n\n받아 오면 게임이 시각을 알려 주기 전에도 알릴 수 있습니다. 서버로 보내는 것은 앱 버전과 공통 키뿐입니다(IP는 저장하지 않음).\n\n받지 않아도 모든 기능을 쓸 수 있고, 이때는 게임이 알려 준 시각을 씁니다. 설정에서 언제든 바꿀 수 있습니다.",
            "이번 주 기본 시각 받기", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        ScheduleConsent.IsChecked = true;
        _controller.SetScheduleConsent(true);
    }

    private void OnShowNextEventChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (ShowNextEvent.IsChecked == true) AskScheduleConsent();
        _controller.SetShowNextEvent(ShowNextEvent.IsChecked == true);
    }

    private void OnBossChanged(object sender, RoutedEventArgs e)
    {
        if ((sender == BossNahma || sender == ArtifactAlert) && ((CheckBox)sender).IsChecked == true) AskScheduleConsent();
        bool kaira = BossKaira.IsChecked == true, agro = BossAgro.IsChecked == true, nahma = BossNahma.IsChecked == true, artifact = ArtifactAlert.IsChecked == true, sigong = BossSigong.IsChecked == true, rift = BossRift.IsChecked == true, sound = BossSound.IsChecked == true;
        var minutes = new List<int>();
        if (Boss10.IsChecked == true) minutes.Add(10);
        if (Boss5.IsChecked == true) minutes.Add(5);
        if (Boss1.IsChecked == true) minutes.Add(1);
        if (Boss0.IsChecked == true) minutes.Add(0);
        _controller.SetBossSettings(kaira, agro, nahma, artifact, sigong, rift, sound, minutes.ToArray());
        RefreshBoss(DateTimeOffset.Now);
    }

    private void OnBossVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BossVolumeText is null) return; // during InitializeComponent
        BossVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetBossVolume((int)e.NewValue);
    }

    /// <summary>Knob let go: the chime plays once at the new volume.</summary>
    private void OnBossVolumeDone(object sender, MouseButtonEventArgs e) => _controller.PlayBossPreview();

    private void OnBossTest(object sender, RoutedEventArgs e) => _controller.TestBossAlert();

    private void OnTargetChanged(object sender, RoutedEventArgs e)
    {
        var classes = TargetClassPanel.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (int)b.Tag).ToArray();
        if (sender is CheckBox { IsChecked: true } && sender != TargetAlert) TargetAlert.IsChecked = true;   // a class was ticked: the alert is switched on with it
        _controller.SetTargetAlert(TargetAlert.IsChecked == true, classes);
        RefreshTarget();
    }

    // The two debuff alerts have the same shape: a switch, a list of names (per class, then the others), a volume and a test.
    private sealed class DebuffSection(CheckBox enable, StackPanel panel, Slider slider, TextBlock volumeText)
    {
        public CheckBox Enable { get; } = enable;
        public StackPanel Panel { get; } = panel;
        public Slider Slider { get; } = slider;
        public TextBlock VolumeText { get; } = volumeText;
        public string Signature = "";
        // the groups of the list: header, its names and the box panel (a group is opened by a click on its header; it stays open when the list is built again)
        public List<(TextBlock Header, string Title, string[] Names, WrapPanel Wrap)> Groups { get; } = [];
        public HashSet<string> Open { get; } = [];
        public bool Built;
        public IEnumerable<CheckBox> Boxes => Panel.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<CheckBox>());
    }

    private DebuffSection? _mine, _aimed;
    private DebuffSection Mine => _mine ??= new DebuffSection(DebuffAlert, DebuffPanel, DebuffVolumeSlider, DebuffVolumeText);
    private DebuffSection Aimed => _aimed ??= new DebuffSection(TargetDebuffAlert, TargetDebuffPanel, TargetDebuffVolumeSlider, TargetDebuffVolumeText);

    private static string[] Chosen(DebuffSection s) => s.Boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray();

    private void OnDebuffChanged(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { IsChecked: true } && sender != Mine.Enable) Mine.Enable.IsChecked = true;   // a debuff was ticked: the alert is switched on with it
        _controller.SetDebuffAlert(Mine.Enable.IsChecked == true, Chosen(Mine));
        RefreshDebuff();
    }

    private void OnTargetDebuffChanged(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { IsChecked: true } && sender != Aimed.Enable) Aimed.Enable.IsChecked = true;
        _controller.SetTargetDebuffAlert(Aimed.Enable.IsChecked == true, Chosen(Aimed));
        RefreshDebuff();
    }

    /// <summary>
    /// The lists: the debuffs known by name, per class (<see cref="DebuffWatcher.Catalog"/>), and below them the others that were chosen (and, for the one on me, that landed on me since the start;
    /// new ones are added while the window is open).
    /// </summary>
    private void OnSelfBuffChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is CheckBox { IsChecked: true } && sender != SelfBuffAlert) SelfBuffAlert.IsChecked = true;   // a buff was ticked: the alert is switched on with it
        string[] names = [.. new[] { (SelfBuffGuwon, "구원"), (SelfBuffGyegye, "결계의 주문"), (SelfBuffJeonu, "전우 보호"), (SelfBuffNezakan, "네자칸의 방패"), (SelfBuffChadan, "차단의 권능") }.Where(x => x.Item1.IsChecked == true).Select(x => x.Item2)];
        _controller.SetSelfBuffAlert(SelfBuffAlert.IsChecked == true, names);
        RefreshSelfBuff();
    }

    private void OnSelfBuffVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SelfBuffVolumeText is null) return; // during InitializeComponent
        SelfBuffVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetSelfBuffVolume((int)e.NewValue);
    }

    private void OnSelfBuffVolumeDone(object sender, MouseButtonEventArgs e) => _controller.PlaySelfBuffPreview();

    private void OnSelfBuffTest(object sender, RoutedEventArgs e) => _controller.PlaySelfBuffPreview();

    private void OnNearbyMoveChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.SetNearbyMoveMode(NearbyMoveMode.IsChecked == true);
    }

    private void OnNearbyResetPosition(object sender, RoutedEventArgs e) => _controller.ResetNearbyVictimPosition();

    private void OnNearbyPreview(object sender, RoutedEventArgs e) => _controller.PreviewNearbyVictims();

    private void OnNearbyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.SetNearbyVictimBoard(NearbyVictimBoard.IsChecked == true);
    }

    private void OnNearbyFontSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (NearbyFontText is null) return; // during InitializeComponent
        NearbyFontText.Text = $"{e.NewValue:0}";
        if (_loading) return;
        _controller.SetNearbyVictimFontSize(e.NewValue);
    }

    private void OnNearbyMax(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (NearbyMaxText is null) return; // during InitializeComponent
        NearbyMaxText.Text = $"{e.NewValue:0}명";
        if (_loading) return;
        _controller.SetNearbyVictimMax((int)Math.Round(e.NewValue));
    }

    private void OnKillRepeatChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.SetKillRepeatAlert(KillRepeatAlert.IsChecked == true);
        RefreshKillRepeat();
    }

    private void OnKillRepeatVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (KillRepeatVolumeText is null) return; // during InitializeComponent
        KillRepeatVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetKillRepeatVolume((int)e.NewValue);
    }

    private void OnKillRepeatVolumeDone(object sender, MouseButtonEventArgs e) => _controller.PlayKillRepeatPreview();

    private void OnKillRepeatTest(object sender, RoutedEventArgs e) => _controller.PlayKillRepeatPreview();

    private void RefreshKillRepeat()
    {
        bool was = _loading;
        _loading = true;   // filling the controls is not the user moving them (the font slider would show the preview)
        try { FillKillRepeat(); }
        finally { _loading = was; }
    }

    private void FillKillRepeat()
    {
        var s = _controller.Settings;
        KillRepeatAlert.IsChecked = s.KillRepeatAlert;
        NearbyVictimBoard.IsChecked = s.NearbyVictimBoard;
        NearbyMoveMode.IsChecked = _controller.NearbyMoveMode;
        if (NearbyFontSlider.Value != s.NearbyVictimFontSize) NearbyFontSlider.Value = s.NearbyVictimFontSize;
        NearbyFontText.Text = $"{s.NearbyVictimFontSize:0}";
        if (NearbyMaxSlider.Value != s.NearbyVictimMax) NearbyMaxSlider.Value = s.NearbyVictimMax;
        NearbyMaxText.Text = $"{s.NearbyVictimMax}명";
        KillRepeatVolumeSlider.IsEnabled = s.KillRepeatAlert;
        if (KillRepeatVolumeSlider.Value != s.KillRepeatVolume) KillRepeatVolumeSlider.Value = s.KillRepeatVolume;
        KillRepeatVolumeText.Text = $"{s.KillRepeatVolume}%";
    }

    private void RefreshSelfBuff()
    {
        var s = _controller.Settings;
        SelfBuffAlert.IsChecked = s.SelfBuffAlert;
        SelfBuffGuwon.IsChecked = s.SelfBuffNames.Contains("구원");
        SelfBuffGyegye.IsChecked = s.SelfBuffNames.Contains("결계의 주문");
        SelfBuffJeonu.IsChecked = s.SelfBuffNames.Contains("전우 보호");
        SelfBuffNezakan.IsChecked = s.SelfBuffNames.Contains("네자칸의 방패");
        SelfBuffChadan.IsChecked = s.SelfBuffNames.Contains("차단의 권능");
        SelfBuffVolumeSlider.IsEnabled = s.SelfBuffAlert;
        if (SelfBuffVolumeSlider.Value != s.SelfBuffVolume) SelfBuffVolumeSlider.Value = s.SelfBuffVolume;
        SelfBuffVolumeText.Text = $"{s.SelfBuffVolume}%";
    }

    private void OnBuffBoardFontSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BuffBoardFontText is null) return; // during InitializeComponent
        BuffBoardFontText.Text = $"{e.NewValue:0.#}";
        if (_loading) return;
        _controller.SetBuffBoardFontSize(e.NewValue);
    }

    private void OnMarkAlertChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        MarkAlertVolumeSlider.IsEnabled = MarkAlert.IsChecked == true;
        _controller.SetMarkAlert(MarkAlert.IsChecked == true, (int)MarkAlertVolumeSlider.Value);
    }

    private void OnMarkAlertVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MarkAlertVolumeText is null) return; // during InitializeComponent
        MarkAlertVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetMarkAlert(MarkAlert.IsChecked == true, (int)e.NewValue);
    }

    private void OnMarkAlertTest(object sender, MouseButtonEventArgs e) => _controller.PlayMarkAlertPreview();

    private void OnMarkBoardFontSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MarkBoardFontText is null) return; // during InitializeComponent
        MarkBoardFontText.Text = $"{e.NewValue:0.#}";
        if (_loading) return;
        _controller.SetMarkBoardFontSize(e.NewValue);
    }


    private void OnAimedSkillChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not CheckBox { Tag: uint group } box) return;
        _controller.SetAimedSkillShown(group, box.IsChecked == true);
    }

    private void OnCooldownBoardFontSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CooldownBoardFontText is null) return; // during InitializeComponent
        CooldownBoardFontText.Text = $"{e.NewValue:0.#}";
        if (AimedFontSlider is not null && AimedFontSlider.Value != e.NewValue) AimedFontSlider.Value = e.NewValue;   // (the same window: both sliders show the one size)
        if (_loading) return;
        _controller.SetCooldownBoardFontSize(e.NewValue);
    }

    private void OnAimedFontSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (AimedFontText is null) return; // during InitializeComponent
        AimedFontText.Text = $"{e.NewValue:0.#}";
        if (CooldownBoardFontSlider is not null && CooldownBoardFontSlider.Value != e.NewValue) CooldownBoardFontSlider.Value = e.NewValue;   // saves through its own handler
    }

    private void OnAimedThroughChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        CooldownBoardAlwaysThrough.IsChecked = AimedAlwaysThrough.IsChecked;
        OnCooldownBoardChanged(sender, e);
    }

    private void OnCooldownReduction(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CooldownReductionText is null) return; // during InitializeComponent
        CooldownReductionText.Text = $"{e.NewValue:0.0}%";
        if (_loading) return;
        _controller.SetCooldownReduction(e.NewValue);
    }

    private async void OnDevCode(object sender, RoutedEventArgs e)
    {
        DevCodeButton.IsEnabled = false;
        DevCodeNote.Text = "확인하는 중...";
        string problem = await _controller.UnlockDeveloper(DevCodeBox.Password);
        DevCodeBox.Clear();
        DevCodeButton.IsEnabled = true;
        ShowDevMode(problem);
    }

    private async void OnSendPacketsNow(object sender, RoutedEventArgs e)
    {
        SendPacketsButton.IsEnabled = false;
        SendPacketsNote.Text = "보내는 중...";
        SendPacketsNote.Text = await _controller.SendPacketsNow();
        SendPacketsButton.IsEnabled = true;
    }

    private void OnDevOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.SetDevEnabled(DevEnabledBox.IsChecked == true, DevUploadBox.IsChecked == true);
        ShowDevMode();
    }

    private void ShowDevMode(string problem = "")
    {
        bool on = _controller.DevMode, has = _controller.HasDevToken;
        DevCodeRow.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        DevOptions.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        _loading = true;
        DevEnabledBox.IsChecked = on;
        DevUploadBox.IsChecked = _controller.Settings.UploadPackets;
        DevUploadBox.IsEnabled = on;
        _loading = false;
        DevCodeNote.Text = has ? (on ? "개발자 모드를 쓰는 중입니다. 앱을 업데이트해도 유지됩니다. 패킷 녹화는 다음 측정 시작부터 적용됩니다." : "개발자 모드가 꺼져 있습니다. 켜면 코드를 다시 넣지 않아도 됩니다.") : problem;
    }

    private void OnAimedCooldownBoardChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.SetAimedCooldownBoard(ShowAimedCooldownBoard.IsChecked == true);
    }

    private void OnShareCooldownsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ShareCooldowns.IsChecked = _controller.SetShareCooldowns(ShareCooldowns.IsChecked == true);
    }

    private void OnCooldownSkillChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not CheckBox { Tag: uint group } box) return;
        _controller.SetCooldownSkillShown(group, box.IsChecked == true);
    }

    private void OnCooldownBoardChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AimedAlwaysThrough.IsChecked = CooldownBoardAlwaysThrough.IsChecked;
        _controller.SetCooldownBoard(ShowCooldownBoard.IsChecked == true, CooldownBoardAlwaysThrough.IsChecked == true);
    }
    private void OnMarkBoardChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.SetMarkBoard(ShowMarkBoard.IsChecked == true, MarkBoardAlwaysThrough.IsChecked == true);
    }

    private void OnBuffBoardOrderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || BuffBoardOrder.SelectedIndex < 0) return;
        _controller.SetTargetBuffBoard(TargetBuffBoard.IsChecked == true, [.. TargetBuffBoardList.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => (string)x.Content)], BuffBoardAlwaysThrough.IsChecked == true, BuffBoardDebuffs.IsChecked == true, [.. BuffBoardDebuffBoxes().Where(x => x.IsChecked == true).Select(x => (string)x.Tag)], BuffBoardOrder.SelectedIndex);
    }

    private IEnumerable<CheckBox> BuffBoardDebuffBoxes() => BuffBoardDebuffPanel.Children.OfType<WrapPanel>().SelectMany(w => w.Children.OfType<CheckBox>());

    /// <summary>"▸ 검성 (2/6)": closed or open, and how many of its debuffs are chosen.</summary>
    private void BuffBoardHeader(TextBlock header)
    {
        var wrap = (WrapPanel)BuffBoardDebuffPanel.Children[BuffBoardDebuffPanel.Children.IndexOf(header) + 1];
        int count = wrap.Children.OfType<CheckBox>().Count(b => b.IsChecked == true);
        header.Text = (wrap.Visibility == Visibility.Visible ? "▾ " : "▸ ") + (string)header.Tag + $" ({count}/{wrap.Children.Count})";
        header.Foreground = (System.Windows.Media.Brush)FindResource(count > 0 ? "AccentBrush" : "FaintBrush");
    }

    private void BuildBuffBoardDebuffs()
    {
        if (BuffBoardDebuffPanel.Children.Count > 0) return;
        foreach (var (group, names) in DebuffWatcher.Catalog)
        {
            var header = new TextBlock { Style = (Style)FindResource("Note"), Margin = new Thickness(0, 6, 0, 0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand, Tag = group };
            var wrap = new WrapPanel { Visibility = Visibility.Collapsed };
            header.MouseLeftButtonUp += (_, _) =>
            {
                wrap.Visibility = wrap.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                BuffBoardHeader(header);
            };
            foreach (var name in names)
            {
                var box = new CheckBox { Content = name, Tag = name, Margin = new Thickness(0, 3, 16, 3) };
                box.Click += (s, e) => { OnTargetBuffBoardChanged(s, e); BuffBoardHeader(header); };
                wrap.Children.Add(box);
            }
            BuffBoardDebuffPanel.Children.Add(header);
            BuffBoardDebuffPanel.Children.Add(wrap);
        }
    }

    private void OnBuffBoardDebuffAll(object sender, RoutedEventArgs e)
    {
        bool on = (string)((Button)sender).Tag == "1";
        foreach (var box in BuffBoardDebuffBoxes()) box.IsChecked = on;
        foreach (var header in BuffBoardDebuffPanel.Children.OfType<TextBlock>()) BuffBoardHeader(header);
        OnTargetBuffBoardChanged(BuffBoardDebuffs, e);
    }

    private void OnArenaAutoInfoChanged(object sender, RoutedEventArgs e) => _controller.SetArenaAutoInfo(ArenaAutoInfo.IsChecked == true);

    private void OnTargetBuffBoardChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is CheckBox { IsChecked: true, Tag: string } debuffBox && BuffBoardDebuffBoxes().Contains(debuffBox)) BuffBoardDebuffs.IsChecked = true;   // a debuff was ticked: debuffs are switched on with it
        if (sender is CheckBox { IsChecked: true } && sender != TargetBuffBoard && sender != BuffBoardAlwaysThrough && sender != BuffBoardDebuffs) TargetBuffBoard.IsChecked = true;
        string[] names = [.. TargetBuffBoardList.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => (string)x.Content)];
        _controller.SetTargetBuffBoard(TargetBuffBoard.IsChecked == true, names, BuffBoardAlwaysThrough.IsChecked == true, BuffBoardDebuffs.IsChecked == true, [.. BuffBoardDebuffBoxes().Where(x => x.IsChecked == true).Select(x => (string)x.Tag)], Math.Max(0, BuffBoardOrder.SelectedIndex));
    }

    private void OnTargetBuffChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is CheckBox { IsChecked: true } && sender != TargetBuffAlert) TargetBuffAlert.IsChecked = true;   // a buff was ticked: the alert is switched on with it
        string[] names = [.. new[] { (TargetBuffGuwon, "구원"), (TargetBuffGeunseong, "근성"), (TargetBuffGyegye, "결계의 주문"), (TargetBuffDongmyeon, "동면"), (TargetBuffBinggap, "빙설의 갑주"), (TargetBuffDaeyeok, "명령: 대역"), (TargetBuffGangbo, "강철 보호막"), (TargetBuffDaejayeon, "대자연의 숨결"), (TargetBuffGangin, "강인함"), (TargetBuffJeonu, "전우 보호"), (TargetBuffNezakan, "네자칸의 방패"), (TargetBuffChadan, "차단의 권능"), (TargetBuffIjung, "이중 갑옷"), (TargetBuffGogyeol, "고결의 갑주"), (TargetBuffGyunhyeong, "균형의 갑옷"), (TargetBuffJikel, "지켈의 축복"), (TargetBuffChwichwi, "착취"), (TargetBuffDolgyeok, "돌격 자세"), (TargetBuffPado, "파동의 갑주") }.Where(x => x.Item1.IsChecked == true).Select(x => x.Item2)];
        _controller.SetTargetBuffAlert(TargetBuffAlert.IsChecked == true, names);
        RefreshTargetBuff();
    }

    private void OnTargetBuffVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TargetBuffVolumeText is null) return; // during InitializeComponent
        TargetBuffVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetTargetBuffVolume((int)e.NewValue);
    }

    private void OnTargetBuffVolumeDone(object sender, MouseButtonEventArgs e) => _controller.PlayTargetBuffPreview();

    private void OnTargetBuffTest(object sender, RoutedEventArgs e) => _controller.PlayTargetBuffPreview();

    private void RefreshTargetBuff()
    {
        var s = _controller.Settings;
        TargetBuffAlert.IsChecked = s.TargetBuffAlert;
        TargetBuffGuwon.IsChecked = s.TargetBuffNames.Contains("구원");
        TargetBuffGeunseong.IsChecked = s.TargetBuffNames.Contains("근성");
        TargetBuffGyegye.IsChecked = s.TargetBuffNames.Contains("결계의 주문");
        TargetBuffDongmyeon.IsChecked = s.TargetBuffNames.Contains("동면");
        TargetBuffBinggap.IsChecked = s.TargetBuffNames.Contains("빙설의 갑주");
        TargetBuffDaeyeok.IsChecked = s.TargetBuffNames.Contains("명령: 대역");
        TargetBuffGangbo.IsChecked = s.TargetBuffNames.Contains("강철 보호막");
        TargetBuffDaejayeon.IsChecked = s.TargetBuffNames.Contains("대자연의 숨결");
        TargetBuffGangin.IsChecked = s.TargetBuffNames.Contains("강인함");
        TargetBuffJeonu.IsChecked = s.TargetBuffNames.Contains("전우 보호");
        TargetBuffNezakan.IsChecked = s.TargetBuffNames.Contains("네자칸의 방패");
        TargetBuffChadan.IsChecked = s.TargetBuffNames.Contains("차단의 권능");
        TargetBuffIjung.IsChecked = s.TargetBuffNames.Contains("이중 갑옷");
        TargetBuffGogyeol.IsChecked = s.TargetBuffNames.Contains("고결의 갑주");
        TargetBuffGyunhyeong.IsChecked = s.TargetBuffNames.Contains("균형의 갑옷");
        TargetBuffJikel.IsChecked = s.TargetBuffNames.Contains("지켈의 축복");
        TargetBuffChwichwi.IsChecked = s.TargetBuffNames.Contains("착취");
        TargetBuffDolgyeok.IsChecked = s.TargetBuffNames.Contains("돌격 자세");
        TargetBuffPado.IsChecked = s.TargetBuffNames.Contains("파동의 갑주");
        if (TargetBuffBoardList.Children.Count == 0)
            foreach (var name in Aion2Meter.Core.BuffWatcher.Names)
            {
                var box = new CheckBox { Content = name, Margin = new Thickness(0, 0, 16, 0) };
                box.Click += OnTargetBuffBoardChanged;
                TargetBuffBoardList.Children.Add(box);
            }
        foreach (var box in TargetBuffBoardList.Children.OfType<CheckBox>()) box.IsChecked = s.TargetBuffBoardNames.Contains((string)box.Content);
        TargetBuffBoard.IsChecked = s.TargetBuffBoard;
        ShowMarkBoard.IsChecked = s.ShowMarkBoard;
        MarkBoardAlwaysThrough.IsChecked = s.MarkBoardAlwaysThrough;
        if (MarkBoardFontSlider.Value != s.MarkBoardFontSize) MarkBoardFontSlider.Value = s.MarkBoardFontSize;
        MarkBoardFontText.Text = $"{s.MarkBoardFontSize:0.#}";
        ShowDevMode();
        ShowCooldownBoard.IsChecked = s.ShowCooldownBoard;
        ShowAimedCooldownBoard.IsChecked = s.ShowAimedCooldownBoard;
        ShareCooldowns.IsChecked = s.ShareCooldowns;
        CooldownSkillList.Children.Clear();
        foreach (var skill in CooldownBoard.Skills.Where(k => !CooldownBoard.AimedOnly.Contains(k.Group)))
        {
            var box = new CheckBox { Content = skill.Name, Tag = skill.Group, IsChecked = !s.CooldownHiddenSkills.Contains(skill.Group), Margin = new Thickness(0, 2, 0, 0) };
            box.Click += OnCooldownSkillChanged;
            CooldownSkillList.Children.Add(box);
        }
        AimedSkillList.Children.Clear();
        foreach (var skill in CooldownBoard.Skills)
        {
            var box = new CheckBox { Content = skill.Name, Tag = skill.Group, IsChecked = !s.AimedHiddenSkills.Contains(skill.Group), Margin = new Thickness(0, 2, 0, 0) };
            box.Click += OnAimedSkillChanged;
            AimedSkillList.Children.Add(box);
        }
        CooldownBoardAlwaysThrough.IsChecked = AimedAlwaysThrough.IsChecked = s.CooldownBoardAlwaysThrough;
        if (CooldownBoardFontSlider.Value != s.CooldownBoardFontSize) CooldownBoardFontSlider.Value = s.CooldownBoardFontSize;
        CooldownBoardFontText.Text = $"{s.CooldownBoardFontSize:0.#}";
        if (CooldownReductionSlider.Value != s.CooldownReduction) CooldownReductionSlider.Value = s.CooldownReduction;
        CooldownReductionText.Text = $"{s.CooldownReduction:0.0}%";
        MarkAlert.IsChecked = s.MarkAlert;
        MarkAlertVolumeSlider.IsEnabled = s.MarkAlert;
        if (MarkAlertVolumeSlider.Value != s.MarkAlertVolume) MarkAlertVolumeSlider.Value = s.MarkAlertVolume;
        MarkAlertVolumeText.Text = $"{s.MarkAlertVolume}%";
        BuffBoardAlwaysThrough.IsChecked = s.BuffBoardAlwaysThrough;
        ArenaAutoInfo.IsChecked = s.ArenaAutoInfo;
        BuffBoardDebuffs.IsChecked = s.BuffBoardDebuffs;
        if (BuffBoardFontSlider.Value != s.BuffBoardFontSize) BuffBoardFontSlider.Value = s.BuffBoardFontSize;
        BuffBoardFontText.Text = $"{s.BuffBoardFontSize:0.#}";
        if (BuffBoardOrder.SelectedIndex != s.BuffBoardOrder) BuffBoardOrder.SelectedIndex = s.BuffBoardOrder;
        BuildBuffBoardDebuffs();
        foreach (var box in BuffBoardDebuffBoxes()) box.IsChecked = s.BuffBoardDebuffNames.Contains((string)box.Tag);
        foreach (var header in BuffBoardDebuffPanel.Children.OfType<TextBlock>()) BuffBoardHeader(header);
        TargetBuffVolumeSlider.IsEnabled = s.TargetBuffAlert;
        if (TargetBuffVolumeSlider.Value != s.TargetBuffVolume) TargetBuffVolumeSlider.Value = s.TargetBuffVolume;
        TargetBuffVolumeText.Text = $"{s.TargetBuffVolume}%";
    }

#if DEVBUILD
    private CheckBox? _recordAll;
#endif

    // ---- the blocks of the "부가기능" tab (PageDebuff): a click on the title folds or opens one; what is open is kept in the settings (all folded at first)
    private readonly List<(TextBlock Header, string Title, CheckBox? Main, StackPanel Body)> _cards = [];

    private void MakeCardsCollapsible(Panel page)
    {
        foreach (var card in page.Children.OfType<Border>())
        {
            if (card.Child is not StackPanel inner || inner.Children.Count < 2 || inner.Children[0] is not TextBlock header) continue;
            string title = header.Text;
            // everything under the title goes into one panel, so that folding it does not touch what the code shows or hides inside it
            var body = new StackPanel();
            foreach (var child in inner.Children.OfType<UIElement>().Skip(1).ToList()) { inner.Children.Remove(child); body.Children.Add(child); }
            inner.Children.Add(body);
            header.Cursor = Cursors.Hand;
            header.ToolTip = "누르면 접거나 펼칩니다";
            var main = body.Children.OfType<CheckBox>().FirstOrDefault();
            _cards.Add((header, title, main, body));
            header.MouseLeftButtonUp += (_, _) =>
            {
                var open = _controller.Settings.OpenCards.ToHashSet();
                if (!open.Add(title)) open.Remove(title);
                _controller.SetOpenCards([.. open]);
                UpdateCardHeaders();
            };
        }
        page.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => Dispatcher.BeginInvoke(UpdateCardHeaders)));   // (a switch was clicked: the "켜짐" of the title)
        UpdateCardHeaders();
    }

    /// <summary>The title of every block: the arrow of its state and "켜짐" when its switch is on.</summary>
    private void UpdateCardHeaders()
    {
        var open = _controller.Settings.OpenCards;
        foreach (var (header, title, main, body) in _cards)
        {
            bool isOpen = open.Contains(title);
            body.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;
            header.Text = (isOpen ? "▾ " : "▸ ") + title + (main?.IsChecked == true ? "   · 켜짐" : "");
        }
    }

    private bool _loadingTones;
    private readonly List<int> _toneValues = [];   // the tone number of every entry of the lists (built-in ones, then the ones the user added)

    /// <summary>The rows of "내 알림음": the name (editable), a button to hear it and one to remove it.</summary>
    private string _soundRows = "";

    private void LoadCustomSounds()
    {
        // the window is refreshed every second: the rows are made again only when a sound was added, removed or renamed (a name being typed must not be thrown away)
        string signature = string.Join("|", _controller.Settings.CustomSounds.Select(x => x.Id + ":" + x.Name));
        if (signature == _soundRows && CustomSoundList.Children.Count == _controller.Settings.CustomSounds.Count) return;
        _soundRows = signature;
        CustomSoundList.Children.Clear();
        foreach (var sound in _controller.Settings.CustomSounds.ToList())
        {
            int id = sound.Id;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var remove = new Button { Content = "삭제", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
            var hear = new Button { Content = "듣기", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
            var name = new TextBox { Text = sound.Name, MaxLength = 30, Padding = new Thickness(4, 2, 4, 2), ToolTip = "이름을 바꾸고 Enter" };
            DockPanel.SetDock(remove, Dock.Right);
            DockPanel.SetDock(hear, Dock.Right);
            hear.Click += (_, _) => _controller.PlayCustomPreview(id);
            remove.Click += (_, _) => { _controller.RemoveCustomSound(id); AddSoundNote.Text = ""; RefreshDebuff(); };
            void Commit()
            {
                if (name.Text == sound.Name) return;
                name.Text = _controller.RenameCustomSound(id, name.Text);
                LoadTones();
            }
            name.LostKeyboardFocus += (_, _) => Commit();
            name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); Keyboard.ClearFocus(); } };
            row.Children.Add(remove);
            row.Children.Add(hear);
            row.Children.Add(name);
            CustomSoundList.Children.Add(row);
        }
        AddSoundButton.IsEnabled = _controller.Settings.CustomSounds.Count < Controller.MaxCustomSounds;
    }

    private void OnAddSound(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "알림음 파일", Filter = "소리 파일 (*.wav;*.mp3)|*.wav;*.mp3", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        AddSoundNote.Text = _controller.AddCustomSound(dialog.FileName) ?? "";
        RefreshDebuff();
    }

    /// <summary>Every alert that has a sound of its own: its key (the Tag of its list), the name shown next to a sound that it uses, its list and the sound now set.</summary>
    private List<(string Tag, string Title, ComboBox Box, int Tone, bool On)> ToneUsers()
    {
        var s = _controller.Settings;
        return
        [
            ("boss", "필드보스·컨텐츠 알림", BossTone, s.BossTone, s.BossSound),
            ("target", "조준한 상대 직업 알림", TargetTone, s.TargetTone, s.TargetAlert),
            ("debuff", "나에게 걸린 디버프 알림", DebuffTone, s.DebuffTone, s.DebuffAlert),
            ("targetDebuff", "조준한 상대 디버프 알림", TargetDebuffTone, s.TargetDebuffTone, s.TargetDebuffAlert),
            ("targetBuff", "조준한 상대 버프 알림", TargetBuffTone, s.TargetBuffTone, s.TargetBuffAlert),
            ("selfBuff", "나에게 걸린 버프 알림", SelfBuffTone, s.SelfBuffTone, s.SelfBuffAlert),
            ("killRepeat", "많이 잡은 상대 알림", KillRepeatTone, s.KillRepeatTone, s.KillRepeatAlert),
        ];
    }

    private string ToneName(int tone) => tone >= AlertTone.CustomBase
        ? _controller.Settings.CustomSounds.FirstOrDefault(x => AlertTone.CustomBase + x.Id == tone)?.Name ?? "내 알림음"
        : AlertTone.ToneNames[Math.Clamp(tone, 0, AlertTone.ToneNames.Length - 1)];

    private static string ToneLabel(int number, string name) => $"{number}. {(name.Length > 22 ? name[..22] + "…" : name)}";

    /// <summary>The list of sounds of every alert, with the one that is set (without playing it).</summary>
    private void LoadTones()
    {
        var s = _controller.Settings;
        _loadingTones = true;
        _toneValues.Clear();
        var labels = new List<string>();
        var users = ToneUsers();
        string Used(int tone) => users.Where(u => u.On && u.Tone == tone).Select(u => u.Title).ToList() is { Count: > 0 } names ? " - " + string.Join(", ", names) : "";
        for (int i = 0; i < AlertTone.ToneNames.Length; i++) { _toneValues.Add(i); labels.Add(ToneLabel(i + 1, AlertTone.ToneNames[i]) + Used(i)); }
        for (int i = 0; i < s.CustomSounds.Count; i++) { _toneValues.Add(AlertTone.CustomBase + s.CustomSounds[i].Id); labels.Add(ToneLabel(AlertTone.ToneNames.Length + i + 1, s.CustomSounds[i].Name) + Used(AlertTone.CustomBase + s.CustomSounds[i].Id)); }
        foreach (var (_, _, box, tone, _) in users)
        {
            // (the lists are filled again only when they changed: an open list must not be closed by the refresh every second)
            if (box.Items.Count != labels.Count || !labels.SequenceEqual(box.Items.Cast<string>()))
            {
                box.Items.Clear();
                foreach (var label in labels) box.Items.Add(label);
            }
            int index = Math.Max(0, _toneValues.IndexOf(tone));
            if (box.SelectedIndex != index) box.SelectedIndex = index;
        }
        LoadCustomSounds();
        _loadingTones = false;
    }

    private void OnToneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTones || _loading || sender is not ComboBox { Tag: string alert, SelectedIndex: >= 0 } box) return;
        if (box.SelectedIndex >= _toneValues.Count) return;
        int tone = _toneValues[box.SelectedIndex];
        var all = ToneUsers();
        var shared = all.First(u => u.Tag == alert).On ? all.Where(u => u.On && u.Tag != alert && u.Tone == tone).Select(u => u.Title).ToList() : [];   // (only alerts that are switched on: a switched-off one makes no sound)
        _controller.SetTone(alert, tone);
        // (after this handler: the lists are filled again with the new places of use, and an open list must not be changed from inside its own event)
        Dispatcher.BeginInvoke(() =>
        {
            LoadTones();
            if (shared.Count == 0) return;
            string mine = ToneUsers().First(u => u.Tag == alert).Title;
            MessageBox.Show(this, $"'{ToneName(tone)}' 알림음이 다른 알림과 겹칩니다.\n\n겹치는 알림: {string.Join(", ", shared)}\n지금 고른 알림: {mine}\n\n소리만으로는 어느 알림인지 구분하기 어렵습니다. 그대로 쓰셔도 되고, 다른 알림음을 고르셔도 됩니다.",
                "알림음 겹침", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    private void RefreshDebuff()
    {
        LoadTones();
        RefreshTargetBuff();
        RefreshSelfBuff();
        RefreshKillRepeat();
        UpdateCardHeaders();
        var s = _controller.Settings;
        Refresh(Mine, s.DebuffAlert, s.DebuffNames, s.DebuffVolume, _controller.DebuffsSeen, OnDebuffChanged);
        Refresh(Aimed, s.TargetDebuffAlert, s.TargetDebuffNames, s.TargetDebuffVolume, [], OnTargetDebuffChanged);
    }

    private void Refresh(DebuffSection section, bool enabled, string[] chosen, int volume, IEnumerable<string> seen, RoutedEventHandler changed)
    {
        section.Enable.IsChecked = enabled;
        var inCatalog = DebuffWatcher.CommonNames.ToHashSet();
        var others = chosen.Concat(seen).Where(n => !inCatalog.Contains(n)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        string signature = string.Join(",", others);
        if (signature != section.Signature || section.Panel.Children.Count == 0)
        {
            section.Signature = signature;
            section.Panel.Children.Clear();
            section.Groups.Clear();
            void Group(string title, IEnumerable<string> names)
            {
                var list = names.ToArray();
                // the first time, a group with something chosen in it is open; the rest are closed (the list is long)
                if (!section.Built && list.Any(chosen.Contains)) section.Open.Add(title);
                var header = new TextBlock { Style = (Style)FindResource("Note"), Margin = new Thickness(0, 8, 0, 0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand, Tag = title };
                var wrap = new WrapPanel { Visibility = section.Open.Contains(title) ? Visibility.Visible : Visibility.Collapsed };
                header.MouseLeftButtonUp += (_, _) =>
                {
                    bool open = wrap.Visibility != Visibility.Visible;
                    wrap.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    if (open) section.Open.Add(title); else section.Open.Remove(title);
                    HeaderText(section, header, title, list);
                };
                foreach (var name in list)
                {
                    var box = new CheckBox { Content = name, Tag = name, Margin = new Thickness(0, 3, 16, 3) };
                    box.Click += changed;
                    wrap.Children.Add(box);
                }
                section.Panel.Children.Add(header);
                section.Panel.Children.Add(wrap);
                section.Groups.Add((header, title, list, wrap));
            }
            foreach (var (group, names) in DebuffWatcher.Catalog) Group(group, names);
            if (others.Count > 0) Group(seen.Any() ? "그 밖에 (나에게 걸린 적이 있는 것 등)" : "그 밖에", others);
            section.Built = true;
        }
        foreach (var box in section.Boxes)
        {
            box.IsChecked = chosen.Contains((string)box.Tag);
            box.IsEnabled = true;   // (always: ticking one switches the alert on)
        }
        foreach (var (header, title, list, _) in section.Groups) HeaderText(section, header, title, list);
        section.Slider.IsEnabled = enabled;
        if (section.Slider.Value != volume) section.Slider.Value = volume;
    }

    /// <summary>"▸ 검성 (2/6)": closed or open, and how many of its names are chosen.</summary>
    private void HeaderText(DebuffSection section, TextBlock header, string title, string[] names)
    {
        int count = names.Count(n => section.Boxes.Any(b => (string)b.Tag == n && b.IsChecked == true));
        header.Text = (section.Open.Contains(title) ? "▾ " : "▸ ") + title + (count > 0 ? $" ({count}/{names.Length})" : $" ({names.Length})");
        header.Foreground = (System.Windows.Media.Brush)FindResource(count > 0 ? "AccentBrush" : "FaintBrush");
    }

    private void OnDebuffVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DebuffVolumeText is null) return; // during InitializeComponent
        DebuffVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetDebuffVolume((int)e.NewValue);
    }

    private void OnDebuffVolumeDone(object sender, MouseButtonEventArgs e) => _controller.PlayDebuffPreview();

    private void OnDebuffTest(object sender, RoutedEventArgs e) => _controller.PlayDebuffPreview();

    private void OnTargetDebuffVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TargetDebuffVolumeText is null) return; // during InitializeComponent
        TargetDebuffVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetTargetDebuffVolume((int)e.NewValue);
    }

    private void OnTargetDebuffVolumeDone(object sender, MouseButtonEventArgs e) => _controller.PlayTargetDebuffPreview();

    private void OnTargetDebuffTest(object sender, RoutedEventArgs e) => _controller.PlayTargetDebuffPreview();

    private void RefreshTarget()
    {
        var s = _controller.Settings;
        TargetAlert.IsChecked = s.TargetAlert;
        foreach (var box in TargetClassPanel.Children.OfType<CheckBox>())
        {
            box.IsChecked = s.TargetClasses.Contains((int)box.Tag);
            box.IsEnabled = true;   // (always: ticking one switches the alert on)
        }
        TargetVolumeSlider.IsEnabled = s.TargetAlert;
    }

    private void OnTargetVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TargetVolumeText is null) return; // during InitializeComponent
        TargetVolumeText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetTargetVolume((int)e.NewValue);
    }

    private void OnTargetVolumeDone(object sender, MouseButtonEventArgs e) => _controller.PlayTargetPreview();

    private void OnTargetTest(object sender, RoutedEventArgs e) => _controller.PlayTargetPreview();

    private static string Until(DateTimeOffset at, DateTimeOffset now)
    {
        var left = at - now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return left.TotalHours >= 1 ? $"{(int)left.TotalHours}시간 {left.Minutes}분 후" : $"{left.Minutes}분 {left.Seconds}초 후";
    }

    private void RefreshBoss(DateTimeOffset now)
    {
        var c = _controller;
        BossKaira.IsChecked = c.Settings.BossKaira;
        BossAgro.IsChecked = c.Settings.BossAgro;
        BossNahma.IsChecked = c.Settings.BossNahma;
        BossSigong.IsChecked = c.Settings.BossSigong;
        BossRift.IsChecked = c.Settings.BossRift;
        BossSound.IsChecked = c.Settings.BossSound;
        Boss10.IsChecked = c.Settings.BossMinutes.Contains(10);
        Boss5.IsChecked = c.Settings.BossMinutes.Contains(5);
        Boss1.IsChecked = c.Settings.BossMinutes.Contains(1);
        Boss0.IsChecked = c.Settings.BossMinutes.Contains(0);
        var kaira = c.NextKaira(now);
        string text = $"감시자 카이라: {kaira.ToOffset(FieldBosses.GameOffset):MM-dd HH:mm} ({Until(kaira, now)})";
        var agro = c.NextAgro(now);
        text += $"\n정령왕 아그로: {agro.ToOffset(FieldBosses.GameOffset):MM-dd HH:mm} ({Until(agro, now)})";
        // 나흐마 and 아티쟁 as the game (or the note of the week) says; 시공 and 균열 지대 when they are ticked; what is not known yet says so
        string Line(string name, DateTimeOffset? at, string unknown) =>
            at is { } when ? $"\n{name}: {when.ToOffset(FieldBosses.GameOffset):MM-dd HH:mm} ({Until(when, now)})" : $"\n{name}: {unknown}";
        text += Line("수호신장 나흐마", c.Session.NextNahma(now).At, "아직 모름 (지도의 보스 목록을 열면 알 수 있습니다)");
        text += Line("아티쟁", c.Session.NextArtifact(now).At, "아직 모름 (어비스 창을 열면 알 수 있습니다)");
        if (c.Settings.BossSigong) text += Line("시공", FieldBosses.NextSigong(now), "");
        if (c.Settings.BossRift) text += Line("균열 지대", FieldBosses.NextRift(now), "");
        BossNext.Text = text + "\n(시각은 게임 시간 기준)";
    }
    private string? _forgetResult;

    private void OnUploadWindows(object sender, RoutedEventArgs e)
    {
        // Read the box before the question: the settings window refreshes itself every second, also while the question is open,
        // and would put the box back to the saved (unchecked) value before the answer is looked at.
        bool on = UploadWindows.IsChecked == true;
        if (on)
        {
            var answer = MessageBox.Show(this,
                "한 시간이 끝날 때마다 그 시간의 랭킹 포인트 변화와 처치·사망 기록(시각, 종류, 포인트, 상대의 서버)을 내 캐릭터 이름·서버와 함께 서버로 보냅니다.\n상대 캐릭터의 이름은 보내지 않고, 이 PC에만 남습니다 (기본은 계속, 설정에서 7일·30일로 바꿀 수 있습니다).\n측정 중에 포인트 변화가 없던 구간은 보내지 않습니다.\n동의하면 집계 기준이 게임의 랭킹 초기화 시각으로 고정됩니다.\n\n서버의 기록은 보낸 이 설치(앱)만 읽을 수 있고, 캐릭터 이름과 서버만으로는 조회되지 않습니다. 나중에 랭킹이나 웹사이트에 보여 주게 되면 그 전에 다시 알리고 동의를 받습니다.\n언제든 끄고 이 설치가 보낸 기록을 지울 수 있습니다.\n\n개인정보 처리방침: https://github.com/A2Rank/releases/blob/main/PRIVACY.md (설정 창에서도 볼 수 있습니다)\n\n보내는 데 동의하시겠습니까?",
                "구간 기록 보내기", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                UploadWindows.IsChecked = false;
                return;
            }
        }
        _forgetResult = null;
        _controller.SetUploadWindows(on);
    }

    private async void OnForgetWindows(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "서버에 보낸 내 구간 기록을 모두 지우고, 보내기를 끕니다.\n계속하시겠습니까?", "보낸 기록 삭제",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        ForgetButton.IsEnabled = false;
        UploadStatus.Text = "지우는 중…";
        _forgetResult = await _controller.ForgetWindowsAsync() ?? "서버의 기록을 지웠고 보내기를 껐습니다.";
        Refresh(DateTimeOffset.Now);
    }


    private string? _hotkeyError;

    /// <summary>One row per action: name, a box that records the next key combination, and a clear button.</summary>
    private void BuildHotkeyRows()
    {
        static string Show(string gesture) => gesture.Length == 0 ? "없음" : gesture;
        foreach (var action in HotkeyActions.All)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var clear = new Button { Content = "지우기", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1) };
            var box = new TextBox { Width = 150, IsReadOnly = true, IsReadOnlyCaretVisible = false, Cursor = Cursors.Hand,
                                    Text = Show(_controller.Settings.Binding(action)), TextAlignment = TextAlignment.Center };
            DockPanel.SetDock(clear, Dock.Right);
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(clear);
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = HotkeyActions.Label(action), VerticalAlignment = VerticalAlignment.Center });

            box.GotKeyboardFocus += (_, _) =>
            {
                _controller.SuspendHotkeys();
                box.Text = "키를 누르세요…";
            };
            box.LostKeyboardFocus += (_, _) =>
            {
                box.Text = Show(_controller.Settings.Binding(action));
                _controller.ResumeHotkeys();
                Refresh(DateTimeOffset.Now);
            };
            InputMethod.SetIsInputMethodEnabled(box, false);   // a shortcut is typed, not composed: no Hangul mode in this box
            box.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                if ((e.Key == Key.System ? e.SystemKey : e.Key) == Key.Escape)
                {
                    Keyboard.ClearFocus();
                    return;
                }
                if (Gesture.FromKeyEvent(e) is not { } g) return; // only modifiers so far
                if (!g.IsUsable)
                {
                    _hotkeyError = "Ctrl·Alt·Shift·Win 중 하나와 함께 누르세요 (F1~F12는 단독 가능).";
                    HotkeyNote.Text = _hotkeyError;
                    return;
                }
                _hotkeyError = _controller.SetHotkey(action, g.ToString());
                Keyboard.ClearFocus();
            };
            clear.Click += (_, _) =>
            {
                _hotkeyError = _controller.SetHotkey(action, "");
                box.Text = Show(_controller.Settings.Binding(action));
                Refresh(DateTimeOffset.Now);
            };
            HotkeyRows.Children.Add(row);
        }
    }

    private void OnRecordFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "구간 기록을 저장할 폴더" };
        if (_controller.Settings.RecordFolder is { } current && Directory.Exists(current)) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(this) == true) _controller.SetRecordFolder(dialog.FolderName);
    }

    private SendDataWindow? _sendData;

    private void OnSendData(object sender, RoutedEventArgs e)
    {
        if (_sendData is { IsLoaded: true }) { _sendData.Activate(); return; }
        _sendData = new SendDataWindow(_controller) { Owner = this };
        _sendData.Closed += (_, _) => { _sendData = null; Record.IsChecked = _controller.Settings.RecordPackets; };
        _sendData.Show();
    }

    private void OnRecordOff(object sender, RoutedEventArgs e) => _controller.SetRecordFolder(null);

    private async void OnRecordingFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "원시 패킷 녹화를 저장할 폴더" };
        if (Directory.Exists(_controller.EffectiveRecordingFolder)) dialog.InitialDirectory = _controller.EffectiveRecordingFolder;
        if (dialog.ShowDialog(this) == true) await ChangeRecordingFolder(dialog.FolderName);
    }

    private async void OnRecordingDefault(object sender, RoutedEventArgs e) => await ChangeRecordingFolder(null);

    /// <summary>Switches the recording folder and offers to move the recordings already made into the new one.</summary>
    private async Task ChangeRecordingFolder(string? folder)
    {
        var old = _controller.EffectiveRecordingFolder;
        if (_controller.SetRecordingFolder(folder) is { } problem)
        {
            MessageBox.Show(this, $"이 폴더에는 저장할 수 없습니다.\n{problem}", "원시 패킷 녹화", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var target = _controller.EffectiveRecordingFolder;
        var (count, bytes) = RecordingFolder.Measure(old);
        if (count > 0 && !string.Equals(Path.GetFullPath(old).TrimEnd('\\'), Path.GetFullPath(target).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            var ask = MessageBox.Show(this,
                $"이전 폴더에 있는 녹화 {count}개({bytes / 1048576.0:0.#} MB)도 새 폴더로 옮길까요?\n\n{old}\n→ {target}\n\n(지금 쓰고 있는 녹화는 옮기지 않고 그대로 둡니다.)",
                "원시 패킷 녹화 옮기기", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask == MessageBoxResult.Yes)
            {
                RecordingFolderText.Text = "녹화를 옮기는 중…";
                var (moved, skipped) = await Task.Run(() => RecordingFolder.MoveRecordings(old, target));
                MessageBox.Show(this, $"{moved}개를 옮겼습니다." + (skipped > 0 ? $"\n{skipped}개는 사용 중이거나 옮기지 못해 그대로 두었습니다." : ""),
                    "원시 패킷 녹화 옮기기", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        Refresh(DateTimeOffset.Now);
    }

    private void OnMeasure(object sender, RoutedEventArgs e)
    {
        if (_controller.Session.Measuring) _controller.StopMeasuring();
        else _controller.StartMeasuring();
    }

    private void OnKeepDays(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.Settings.NameKeepDays = Keep7.IsChecked == true ? 7 : Keep30.IsChecked == true ? 30 : 0;
        _controller.ForgetOldNames();
        _controller.SettingsChanged();
    }

    /// <summary>Fills the rates of the line of what I took, and shows them only when they are not the same as the other line's (the caption of the first set says which line it is).</summary>
    private void ShowLiveRx(AppSettings s)
    {
        LiveRatesSame.IsChecked = s.LiveRatesSame;
        // same: the second set shows (greyed) what the first one has; apart: it has its own
        var shown = s.LiveRatesSame ? RateOptions.Names.Where(n => Chosen(s.LiveDealtRates, n)) : s.LiveReceivedRates;
        foreach (var box in LiveRxPanel.Children.OfType<CheckBox>()) box.IsChecked = shown.Contains((string)box.Tag);
        LiveRxPanel.IsEnabled = !s.LiveRatesSame;
        // a line that is not shown has no hit rates to choose: its choices are greyed and locked
        LiveDealtRatesPanel.IsEnabled = s.LiveDealt;
        LiveDealtRatesCaption.Opacity = s.LiveDealt ? 1 : 0.4;
        LiveRatesSame.IsEnabled = s.LiveReceived;
        LiveRxBox.IsEnabled = s.LiveReceived;
        LiveRxCaption.Opacity = s.LiveReceived ? 1 : 0.4;
    }

    private static bool Chosen(RateOptions r, string name) => name switch
    {
        "Crit" => r.Crit, "Back" => r.Back, "Smash" => r.Smash, "Block" => r.Block, "Dodge" => r.Dodge, "Front" => r.Front,
        "Perfect" => r.Perfect, "Multi" => r.Multi, "PerfectBlock" => r.PerfectBlock, "Immune" => r.Immune, _ => r.Regen,
    };

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _controller.Settings;
        s.AutoStart = AutoStart.IsChecked == true;
        s.RunAtLogin = RunAtLogin.IsChecked == true;
        s.AutoUpdate = AutoUpdate.IsChecked == true;
        s.RecordPackets = Record.IsChecked == true;
#if DEVBUILD
        if (_recordAll is not null) s.RecordAll = _recordAll.IsChecked == true;
#endif
        s.ShowKillList = ShowKillList.IsChecked == true;
        s.AlwaysOnTop = AlwaysOnTop.IsChecked == true;
        s.OnlyWithGame = OnlyWithGame.IsChecked == true;
        s.MuteWhenInactive = MuteWhenInactive.IsChecked == true;
        s.PauseWhenHidden = PauseWhenHidden.IsChecked == true;
        s.HideOnGameMenu = HideOnGameMenu.IsChecked == true;
        s.SnapToEdges = SnapToEdges.IsChecked == true;
        s.PassthroughMainOnly = PassthroughMainOnly.IsChecked == true;
        s.LightMode = FullMode.IsChecked != true;
        (s.ShowAllGoal, s.ShowClassGoal) = (ShowAllGoal.IsChecked == true, ShowClassGoal.IsChecked == true);
        GoalAllRank.IsEnabled = s.ShowAllGoal;
        GoalClassRank.IsEnabled = s.ShowClassGoal;
        s.ShowAbyss = ShowAbyss.IsChecked == true;
        s.OverlayCompact = OverlayCompact.IsChecked == true;
        s.AbyssInRecords = AbyssInRecords.IsChecked == true;
        s.KillListByAbyss = KillBasisAbyss.IsChecked == true;
        s.KillListDocked = DockKillList.IsChecked == true;
        s.ShowLive = ShowLive.IsChecked == true;
        s.LiveTotals = LiveTotals.IsChecked == true;
        s.LiveWho = LiveWho.IsChecked == true;
        s.LiveDealt = LiveDealt.IsChecked == true;
        s.LiveReceived = LiveReceived.IsChecked == true;
        s.LiveBars = LiveBars.IsChecked == true;
        s.LiveCrit = LiveCrit.IsChecked == true;
        s.LiveBack = LiveBack.IsChecked == true;
        s.LiveSmash = LiveSmash.IsChecked == true;
        s.LiveBlock = LiveBlock.IsChecked == true;
        s.LiveDodge = LiveDodge.IsChecked == true;
        s.LiveFront = LiveFront.IsChecked == true;
        s.LivePerfect = LivePerfect.IsChecked == true;
        s.LiveMulti = LiveMulti.IsChecked == true;
        s.LivePerfectBlock = LivePerfectBlock.IsChecked == true;
        s.LiveImmune = LiveImmune.IsChecked == true;
        s.LiveRegen = LiveRegen.IsChecked == true;
        s.LiveRatesSame = LiveRatesSame.IsChecked == true;
        if (!s.LiveRatesSame) s.LiveReceivedRates = [.. LiveRxPanel.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => (string)x.Tag)];
        ShowLiveRx(s);
        s.Hotkeys = Hotkeys.IsChecked == true;
        _controller.SettingsChanged();
    }

    private void OnScale(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (UiScaleText is null || FontScaleText is null || UiScaleSlider is null || FontScaleSlider is null) return; // during InitializeComponent
        UiScaleText.Text = $"{UiScaleSlider.Value:0}%";
        FontScaleText.Text = $"{FontScaleSlider.Value:0}%";
        if (_loading) return;
        _controller.SetUiScale(UiScaleSlider.Value / 100, FontScaleSlider.Value / 100);
    }

    private void OnScaleReset(object sender, RoutedEventArgs e)
    {
        UiScaleSlider.Value = 100;
        FontScaleSlider.Value = 100;
    }

    private void OnOpacity(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityText is null || PassOpacityText is null) return; // during InitializeComponent
        bool passthrough = sender == PassOpacitySlider;
        (passthrough ? PassOpacityText : OpacityText).Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetPanelOpacity(e.NewValue / 100, passthrough);
    }

    private void OnKillListOpacity(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (KillOpacityText is null || KillPassOpacityText is null) return; // during InitializeComponent
        bool passthrough = sender == KillPassOpacitySlider;
        (passthrough ? KillPassOpacityText : KillOpacityText).Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetKillListOpacity(e.NewValue / 100, passthrough);
    }

    private void OnLiveOpacity(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LiveOpacityText is null || LivePassOpacityText is null) return; // during InitializeComponent
        bool passthrough = sender == LivePassOpacitySlider;
        (passthrough ? LivePassOpacityText : LiveOpacityText).Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetLiveOpacity(e.NewValue / 100, passthrough);
    }

    private void OnMode(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        // Fixed while the window records are sent (the disabled button cannot be clicked; a shortcut key could still reach it).
        var mode = ModeRanking.IsChecked == true || _controller.Settings.UploadWindows ? ResetMode.RankingReset : ResetMode.OnTheHour;
        _controller.SetResetMode(mode);
        Refresh(DateTimeOffset.Now);
    }

    private void OnThresholdDown(object sender, RoutedEventArgs e) => SetThreshold(_controller.Settings.PinThreshold - 1);
    private void OnThresholdUp(object sender, RoutedEventArgs e) => SetThreshold(_controller.Settings.PinThreshold + 1);

    private void OnLiveHold(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LiveHoldText is null) return; // during InitializeComponent
        LiveHoldText.Text = $"{e.NewValue:0}초";
        if (_loading) return;
        _controller.Settings.LiveHoldSeconds = (int)e.NewValue;
        _controller.SettingsChanged();
    }

    private void OnLiveRowsDown(object sender, RoutedEventArgs e) => SetLiveRows(_controller.Settings.LiveRows - 1);
    private void OnLiveRowsUp(object sender, RoutedEventArgs e) => SetLiveRows(_controller.Settings.LiveRows + 1);

    private void SetLiveRows(int n)
    {
        _controller.Settings.LiveRows = Math.Clamp(n, 3, 40);
        LiveRowsText.Text = _controller.Settings.LiveRows.ToString();
        _controller.SettingsChanged();
    }

    private void SetThreshold(int n)
    {
        _controller.Settings.PinThreshold = Math.Clamp(n, 2, 10);
        ThresholdText.Text = $"{_controller.Settings.PinThreshold}회";
        _controller.SettingsChanged();
    }

    private void OnTitleDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnClose(object sender, RoutedEventArgs e) => Hide();

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Paths.Root);
        Process.Start(new ProcessStartInfo(Paths.Root) { UseShellExecute = true });
    }

    /// <summary>Opens the folder the record files (CSV/TXT) are saved in.</summary>
    private void OnOpenRecordFolder(object sender, RoutedEventArgs e)
    {
        if (_controller.Settings.RecordFolder is not { } folder) return;
        try
        {
            if (!Directory.Exists(folder))
            {
                // A drive that is not there (or a folder that was deleted): say so instead of opening nothing.
                MessageBox.Show(this, $"저장 폴더를 찾을 수 없습니다.\n{folder}\n\n폴더가 있는 드라이브가 연결되어 있는지 확인하거나 [폴더 선택…]으로 다시 골라 주세요.",
                    "기록 파일", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            Log.Write("open record folder: " + ex.Message);
            MessageBox.Show(this, "폴더를 열지 못했습니다: " + ex.Message, "기록 파일", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private ContactWindow? _contact;

    private void OnContact(object sender, RoutedEventArgs e)
    {
        if (_contact is { IsLoaded: true }) { _contact.Activate(); return; }
        _contact = new ContactWindow { Owner = this };
        _contact.Closed += (_, _) => _contact = null;
        _contact.Show();
    }

    private void ShowBackground()
    {
        var s = _controller.Settings;
        BackgroundDimSlider.Value = Math.Round(s.BackgroundImageDim * 100);
        BackgroundDimText.Text = $"{BackgroundDimSlider.Value:0}%";
        BackgroundXSlider.Value = Math.Round(s.BackgroundX * 100);
        BackgroundYSlider.Value = Math.Round(s.BackgroundY * 100);
        BackgroundZoomSlider.Value = Math.Round(s.BackgroundZoom * 100);
        BackgroundXText.Text = $"{BackgroundXSlider.Value:0}%";
        BackgroundYText.Text = $"{BackgroundYSlider.Value:0}%";
        BackgroundZoomText.Text = $"{BackgroundZoomSlider.Value:0}%";
        BackgroundText.Text = s.BackgroundImage is { Length: > 0 } ? "적용 중" : "없음";
        ClearBackgroundButton.IsEnabled = s.BackgroundImage is { Length: > 0 };
    }

    private void OnPickBackground(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "배경 이미지", Filter = "이미지|*.png;*.jpg;*.jpeg;*.webp;*.bmp", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        string? problem = _controller.SetBackgroundImage(dialog.FileName);
        if (problem is not null) MessageBox.Show(this, problem, "배경 이미지", MessageBoxButton.OK, MessageBoxImage.Warning);
        ShowBackground();
    }

    private void OnClearBackground(object sender, RoutedEventArgs e)
    {
        _controller.ClearBackgroundImage();
        ShowBackground();
    }

    private void OnBackgroundView(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BackgroundZoomText is null || BackgroundYText is null || BackgroundXText is null || BackgroundZoomSlider is null || BackgroundYSlider is null || BackgroundXSlider is null) return;   // during InitializeComponent
        BackgroundXText.Text = $"{BackgroundXSlider.Value:0}%";
        BackgroundYText.Text = $"{BackgroundYSlider.Value:0}%";
        BackgroundZoomText.Text = $"{BackgroundZoomSlider.Value:0}%";
        if (_loading) return;
        _controller.SetBackgroundView(BackgroundXSlider.Value / 100, BackgroundYSlider.Value / 100, BackgroundZoomSlider.Value / 100);
    }

    private void OnBackgroundDim(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BackgroundDimText is null) return;   // during InitializeComponent
        BackgroundDimText.Text = $"{e.NewValue:0}%";
        if (_loading) return;
        _controller.SetBackgroundDim(e.NewValue / 100);
    }

    private void BuildThemeButtons()
    {
        ThemeButtons.Children.Clear();
        foreach (var t in Theme.All)
        {
            var panel = Theme.Parse(t.Base);
            var accent = Theme.Parse(t.Accent);
            bool picked = t.Name == _controller.Settings.Theme;
            double lum = (0.299 * panel.R + 0.587 * panel.G + 0.114 * panel.B) / 255;
            var text = lum > 0.5 ? Theme.Parse("#000000") : Theme.Parse("#F1F5F9");
            var chip = new System.Windows.Controls.Border
            {
                Width = 96, Height = 52, Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(8), Cursor = System.Windows.Input.Cursors.Hand,
                Background = new System.Windows.Media.SolidColorBrush(panel),
                BorderBrush = new System.Windows.Media.SolidColorBrush(picked ? accent : System.Windows.Media.Color.FromArgb(0x55, text.R, text.G, text.B)),
                BorderThickness = new Thickness(picked ? 2 : 1), ToolTip = t.Name,
                Child = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = (picked ? "✓ " : "") + t.Name, Foreground = new System.Windows.Media.SolidColorBrush(text), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                        new System.Windows.Controls.Border { Width = 40, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 6, 0, 0), Background = new System.Windows.Media.SolidColorBrush(accent) },
                    },
                },
            };
            var name = t.Name;
            chip.MouseLeftButtonUp += (_, _) => { _controller.SetTheme(name); BuildThemeButtons(); };
            ThemeButtons.Children.Add(chip);
        }
    }

    private bool _suggesting;

    private void OnSuggestChanged(object sender, TextChangedEventArgs e)
    {
        SuggestStatus.Text = $"{SuggestBox.Text.Length} / 500";
        SuggestButton.IsEnabled = !_suggesting && SuggestBox.Text.Trim().Length >= 5;
    }

    /// <summary>"추가기능 건의": the text goes the way of a contact message (tagged, no way to answer, no pictures).</summary>
    private async void OnSuggest(object sender, RoutedEventArgs e)
    {
        _suggesting = true;
        SuggestButton.IsEnabled = false;
        SuggestStatus.Text = "보내는 중…";
        string? problem = await WindowUploader.ContactAsync("[추가기능 건의] " + SuggestBox.Text.Trim(), "", [], CancellationToken.None);
        _suggesting = false;
        if (!IsLoaded) return;
        if (problem is null) { SuggestBox.Clear(); SuggestStatus.Text = "보냈습니다. 감사합니다."; }
        else { SuggestStatus.Text = problem; SuggestButton.IsEnabled = SuggestBox.Text.Trim().Length >= 5; }
    }

    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }
}


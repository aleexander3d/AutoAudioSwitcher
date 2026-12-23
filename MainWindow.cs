using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AutoAudioSwitcher
{
    public sealed class MainWindow : Window
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private sealed class DeviceChoiceItem
        {
            public string Id { get; set; }
            public string FriendlyName { get; set; }
            public bool IsActive { get; set; }
            public string StatusTag { get; set; }
            public Brush DotBrush { get; set; }
            public Brush TagForeground { get; set; }
            public string DisplayText { get; set; }
            public override string ToString() { return DisplayText; }
        }

        private sealed class DetectionChoiceItem
        {
            public DetectionMode Mode { get; set; }
            public string ProfileId { get; set; }
            public string DisplayText { get; set; }
            public Brush DotBrush { get; set; }
            public string StatusTag { get; set; }
            public Brush TagForeground { get; set; }
            public override string ToString() { return DisplayText; }
        }

        private sealed class ConditionChoiceItem
        {
            public ConditionType Condition { get; set; }
            public string DisplayText { get; set; }
            public Brush DotBrush { get; set; }
            public override string ToString() { return DisplayText; }
        }

        private sealed class SimpleChoiceItem
        {
            public string Value { get; set; }
            public string DisplayText { get; set; }
            public Brush DotBrush { get; set; }
            public override string ToString() { return DisplayText; }
        }

        private static string L(string es, string en)
        {
            return Loc.IsEnglish ? en : es;
        }

        private readonly HidDetector _hidDetector;
        private readonly Action<AppConfig, bool> _onConfigChanged;
        private readonly Action _onResetPinnedApps;
        private readonly Action<string, string, bool> _onManualSwitchOutput;
        private readonly Action<string, string, bool> _onManualSwitchMic;
        private readonly Action<string> _onLanguageChanged;

        private AppConfig _currentConfig;
        private EvaluationResult _lastOutEval;
        private EvaluationResult _lastMicEval;
        private AudioDeviceInfo _lastDefaultOut;
        private AudioDeviceInfo _lastDefaultMic;

        private bool _forceClose;
        private bool _suppressAutoSave;
        private bool _rowMenuOpen;
        private bool _pendingRowRefresh;
        private bool _addOutPanelExpanded;
        private bool _addMicPanelExpanded;
        private bool _ruleBuilderExpanded;
        private bool _rulesScopeIsMic;
        private bool _advancedExpanded;
        private DispatcherTimer _savedFlashTimer;

        // Compact single-bar header controls
        private Ellipse _headerStatusDot;
        private TextBlock _headerStatusText;
        private StackPanel _headerMicStatusGroup;
        private Ellipse _headerMicDot;
        private TextBlock _headerMicText;
        private TextBlock _headerAutoLabel;
        private CheckBox _chkMasterAuto;

        // 4 Segmented tab buttons & panels
        private Button _tabBtnOutputs;
        private Button _tabBtnMics;
        private Button _tabBtnRules;
        private Button _tabBtnSettings;
        private Grid _panelOutputs;
        private Grid _panelMics;
        private Grid _panelRules;
        private ScrollViewer _panelSettings;

        // Tab 1: Outputs
        private TextBlock _outExplainer;
        private Border _outLockBanner;
        private TextBlock _outLockBannerText;
        private Button _btnOutUnlock;
        private StackPanel _outListPanel;
        private Button _btnToggleAddOut;
        private Button _btnRefreshOut;
        private Border _addOutPanel;
        private TextBlock _lblAddOutDev;
        private TextBlock _lblAddOutMode;
        private ComboBox _cbAddOutDev;
        private ComboBox _cbAddOutMode;
        private Button _btnAddOutConfirm;
        private Button _btnAddOutCancel;

        // Tab 2: Microphones
        private CheckBox _chkAutoSwitchMic;
        private TextBlock _chkAutoSwitchMicTitle;
        private TextBlock _micExplainer;
        private Border _micLockBanner;
        private TextBlock _micLockBannerText;
        private Button _btnMicUnlock;
        private ScrollViewer _micListScroll;
        private StackPanel _micListPanel;
        private Button _btnToggleAddMic;
        private Button _btnRefreshMic;
        private Border _addMicPanel;
        private TextBlock _lblAddMicDev;
        private TextBlock _lblAddMicMode;
        private ComboBox _cbAddMicDev;
        private ComboBox _cbAddMicMode;
        private Button _btnAddMicConfirm;
        private Button _btnAddMicCancel;

        // Tab 3: Rules (Outputs | Microphones scope)
        private Button _btnScopeOutputs;
        private Button _btnScopeMics;
        private TextBlock _rulesExplainer;
        private StackPanel _templatePillsRow;
        private Button _btnTplPrimary;
        private Button _btnTplSecondary;
        private StackPanel _rulesListPanel;
        private Button _btnToggleRuleBuilder;
        private Border _ruleBuilderPanel;
        private TextBlock _lblRuleTarget;
        private TextBlock _lblRuleType;
        private TextBlock _lblRuleRef;
        private ComboBox _cbRuleTarget;
        private ComboBox _cbRuleType;
        private ComboBox _cbRuleRef;
        private Button _btnRuleConfirm;
        private Button _btnRuleCancel;

        // Tab 4: Settings
        private CheckBox _chkStartup;
        private TextBlock _chkStartupTitle;
        private CheckBox _chkSwitchComm;
        private TextBlock _chkSwitchCommTitle;
        private TextBlock _lblHotkey;
        private ComboBox _cbHotkey;
        private CheckBox _chkNotify;
        private TextBlock _chkNotifyTitle;
        private TextBlock _lblLanguage;
        private ComboBox _cbLanguage;
        private Button _btnToggleAdvanced;
        private TextBlock _advArrow;
        private TextBlock _advTitle;
        private Border _advancedPanel;
        private CheckBox _chkAutoResetPinned;
        private TextBlock _chkAutoResetPinnedTitle;
        private TextBlock _chkAutoResetPinnedDesc;
        private Button _btnResetAppsNow;
        private Button _btnOpenConfigDir;

        // Slim footer bar
        private TextBlock _footerStatusText;
        private TextBlock _footerPathText;

        // Shared styles/templates
        private Style _darkComboBoxStyle;
        private Style _darkComboBoxItemStyle;
        private Style _toggleSwitchStyle;
        private Style _compactToggleStyle;
        private Style _secondaryButtonStyle;
        private Style _pillButtonStyle;
        private Style _iconButtonStyle;
        private Style _dangerIconButtonStyle;
        private Style _primaryButtonStyle;
        private Style _tabButtonStyle;
        private Style _darkScrollViewerStyle;
        private Style _darkMenuStyle;
        private Style _darkMenuItemStyle;
        private Style _darkMenuSepStyle;
        private DataTemplate _choiceItemTemplate;
        private DataTemplate _simpleDotItemTemplate;

        // Brushes
        private readonly Brush _bgWindow = CreateBrush(15, 20, 30);          // #0F141E
        private readonly Brush _bgCard = CreateBrush(24, 31, 44);            // #181F2C
        private readonly Brush _bgRow = CreateBrush(26, 34, 49);             // #1A2231
        private readonly Brush _bgRowWinner = CreateBrush(26, 40, 56);
        private readonly Brush _bgTabBar = CreateBrush(18, 24, 35);          // #121823
        private readonly Brush _bgTabActive = CreateBrush(37, 50, 73);       // #253249
        private readonly Brush _borderCard = CreateBrush(38, 48, 67);        // #263043
        private readonly Brush _borderSubtle = CreateBrush(48, 60, 84);      // #303C54
        private readonly Brush _textPrimary = CreateBrush(241, 245, 249);    // #F1F5F9
        private readonly Brush _textSecondary = CreateBrush(148, 163, 184);  // #94A3B8
        private readonly Brush _textMuted = CreateBrush(100, 116, 139);      // #64748B
        private readonly Brush _greenBrush = CreateBrush(34, 197, 94);       // #22C55E
        private readonly Brush _tealBrush = CreateBrush(45, 212, 191);       // #2DD4BF
        private readonly Brush _blueAccent = CreateBrush(96, 165, 250);      // #60A5FA
        private readonly Brush _blueCore = CreateBrush(59, 130, 246);        // #3B82F6
        private readonly Brush _blueBorder = CreateBrush(50, 99, 184);
        private readonly Brush _amberBrush = CreateBrush(245, 158, 11);      // #F59E0B
        private readonly Brush _grayDot = CreateBrush(100, 116, 139);        // #64748B

        public MainWindow(
            AppConfig initialConfig,
            HidDetector hidDetector,
            Action<AppConfig, bool> onConfigChanged,
            Action onResetPinnedApps,
            Action<string, string, bool> onManualSwitchOutput,
            Action<string, string, bool> onManualSwitchMic,
            Action<string> onLanguageChanged)
        {
            _currentConfig = CloneConfig(initialConfig);
            _hidDetector = hidDetector;
            _onConfigChanged = onConfigChanged;
            _onResetPinnedApps = onResetPinnedApps;
            _onManualSwitchOutput = onManualSwitchOutput;
            _onManualSwitchMic = onManualSwitchMic;
            _onLanguageChanged = onLanguageChanged;

            _addOutPanelExpanded = (_currentConfig.PriorityDevices == null || _currentConfig.PriorityDevices.Count == 0);
            _addMicPanelExpanded = (_currentConfig.MicPriorityDevices == null || _currentConfig.MicPriorityDevices.Count == 0);
            _ruleBuilderExpanded = (_currentConfig.ConditionalRules == null || _currentConfig.ConditionalRules.Count == 0);
            _advancedExpanded = false;

            _savedFlashTimer = new DispatcherTimer();
            _savedFlashTimer.Interval = TimeSpan.FromSeconds(2.4);
            _savedFlashTimer.Tick += delegate
            {
                _savedFlashTimer.Stop();
                SetDefaultFooterHint();
            };

            Title = "AutoAudioSwitcher";
            Width = 600;
            Height = 680;
            MinWidth = 600;
            MaxWidth = 600;
            MinHeight = 680;
            MaxHeight = 680;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = _bgWindow;
            Foreground = _textPrimary;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            TryApplyWindowIcon();
            BuildTemplates();
            BuildLayout();

            _suppressAutoSave = true;
            try
            {
                SyncControlsFromConfig(_currentConfig, SafeIsStartupEnabled());
                ApplyLanguageToUi();
            }
            finally
            {
                _suppressAutoSave = false;
            }

            string cfgPath = ConfigStore.GetConfigPath();
            _footerPathText.Text = System.IO.Path.GetFileName(cfgPath);
            _footerPathText.ToolTip = cfgPath;
            SetDefaultFooterHint();

            UpdateCollapsibles();
            SelectTab("outputs");
            _lastDefaultOut = SafeGetDefaultConsole();
            _lastDefaultMic = SafeGetDefaultCapture();
            UpdateLiveStatus(null, _lastDefaultOut, null, _lastDefaultMic, !_currentConfig.AutoSwitchEnabled);

            Closing += MainWindow_Closing;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ApplyDarkTitleBar();
        }

        private void ApplyDarkTitleBar()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                int useDark = 1;
                if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
                }
                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
                int captionColor = 0x001E140F;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
                int textColor = 0x00F9F5F1;
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
            }
            catch { }
        }

        private void TryApplyWindowIcon()
        {
            try
            {
                string icoPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");
                if (File.Exists(icoPath))
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(icoPath, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    Icon = bmp;
                    return;
                }
            }
            catch { }

            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    using (System.Drawing.Icon extracted = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                    {
                        if (extracted != null)
                        {
                            BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                                extracted.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            src.Freeze();
                            Icon = src;
                        }
                    }
                }
            }
            catch { }
        }

        private void BuildTemplates()
        {
            string comboXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='ComboBox'>" +
                "  <Setter Property='Foreground' Value='#F1F5F9'/>" +
                "  <Setter Property='Background' Value='#1E2738'/>" +
                "  <Setter Property='BorderBrush' Value='#303C54'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='FontSize' Value='12'/>" +
                "  <Setter Property='SnapsToDevicePixels' Value='True'/>" +
                "  <Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Disabled'/>" +
                "  <Setter Property='ScrollViewer.VerticalScrollBarVisibility' Value='Auto'/>" +
                "  <Setter Property='ScrollViewer.CanContentScroll' Value='True'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ComboBox'>" +
                "        <Grid>" +
                "          <ToggleButton x:Name='ToggleButton' Focusable='False' ClickMode='Press' " +
                "                        IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
                "            <ToggleButton.Template>" +
                "              <ControlTemplate TargetType='ToggleButton'>" +
                "                <Border x:Name='Bd' Background='#1E2738' BorderBrush='#303C54' BorderThickness='1' CornerRadius='7' Padding='10,0,8,0'>" +
                "                  <Grid>" +
                "                    <Grid.ColumnDefinitions>" +
                "                      <ColumnDefinition Width='*'/>" +
                "                      <ColumnDefinition Width='18'/>" +
                "                    </Grid.ColumnDefinitions>" +
                "                    <Path x:Name='Arrow' Grid.Column='1' HorizontalAlignment='Right' VerticalAlignment='Center' " +
                "                          Data='M 0 0 L 4 4 L 8 0' Stroke='#94A3B8' StrokeThickness='1.5' " +
                "                          StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round'/>" +
                "                  </Grid>" +
                "                </Border>" +
                "                <ControlTemplate.Triggers>" +
                "                  <Trigger Property='IsMouseOver' Value='True'>" +
                "                    <Setter TargetName='Bd' Property='Background' Value='#243044'/>" +
                "                    <Setter TargetName='Bd' Property='BorderBrush' Value='#475569'/>" +
                "                  </Trigger>" +
                "                  <Trigger Property='IsChecked' Value='True'>" +
                "                    <Setter TargetName='Bd' Property='Background' Value='#243044'/>" +
                "                    <Setter TargetName='Bd' Property='BorderBrush' Value='#3B82F6'/>" +
                "                    <Setter TargetName='Arrow' Property='Stroke' Value='#F1F5F9'/>" +
                "                  </Trigger>" +
                "                </ControlTemplate.Triggers>" +
                "              </ControlTemplate>" +
                "            </ToggleButton.Template>" +
                "          </ToggleButton>" +
                "          <ContentPresenter x:Name='ContentSite' IsHitTestVisible='False' " +
                "                            Content='{TemplateBinding SelectionBoxItem}' " +
                "                            ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' " +
                "                            ContentTemplateSelector='{TemplateBinding ItemTemplateSelector}' " +
                "                            Margin='10,0,28,0' VerticalAlignment='Center' HorizontalAlignment='Stretch'/>" +
                "          <Popup x:Name='Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' " +
                "                 AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>" +
                "            <Grid x:Name='DropDown' SnapsToDevicePixels='True' MinWidth='{TemplateBinding ActualWidth}' MaxHeight='240'>" +
                "              <Border Margin='0,4,0,6' Background='#182132' BorderBrush='#334155' BorderThickness='1' CornerRadius='8'>" +
                "                <ScrollViewer Margin='4' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>" +
                "                  <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Contained'/>" +
                "                </ScrollViewer>" +
                "              </Border>" +
                "            </Grid>" +
                "          </Popup>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string comboItemXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='ComboBoxItem'>" +
                "  <Setter Property='Foreground' Value='#F1F5F9'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Padding' Value='10,7'/>" +
                "  <Setter Property='Margin' Value='0,1'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='HorizontalContentAlignment' Value='Stretch'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ComboBoxItem'>" +
                "        <Border x:Name='ItemBd' Background='{TemplateBinding Background}' CornerRadius='6' Padding='{TemplateBinding Padding}'>" +
                "          <ContentPresenter VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsHighlighted' Value='True'>" +
                "            <Setter TargetName='ItemBd' Property='Background' Value='#253249'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsSelected' Value='True'>" +
                "            <Setter TargetName='ItemBd' Property='Background' Value='#1E3A5F'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string choiceTemplateXaml =
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                "  <Grid HorizontalAlignment='Stretch'>" +
                "    <Grid.ColumnDefinitions>" +
                "      <ColumnDefinition Width='Auto'/>" +
                "      <ColumnDefinition Width='*'/>" +
                "      <ColumnDefinition Width='Auto'/>" +
                "    </Grid.ColumnDefinitions>" +
                "    <Ellipse Grid.Column='0' Width='7' Height='7' Margin='0,0,8,0' VerticalAlignment='Center' Fill='{Binding DotBrush}'/>" +
                "    <TextBlock Grid.Column='1' Text='{Binding DisplayText}' Foreground='#F1F5F9' FontSize='12' TextTrimming='CharacterEllipsis' VerticalAlignment='Center'/>" +
                "    <TextBlock Grid.Column='2' Text='{Binding StatusTag}' Foreground='{Binding TagForeground}' FontSize='10' FontWeight='SemiBold' Margin='8,0,0,0' VerticalAlignment='Center'/>" +
                "  </Grid>" +
                "</DataTemplate>";

            string simpleDotTemplateXaml =
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                "  <Grid HorizontalAlignment='Stretch'>" +
                "    <Grid.ColumnDefinitions>" +
                "      <ColumnDefinition Width='Auto'/>" +
                "      <ColumnDefinition Width='*'/>" +
                "    </Grid.ColumnDefinitions>" +
                "    <Ellipse Grid.Column='0' Width='7' Height='7' Margin='0,0,8,0' VerticalAlignment='Center' Fill='{Binding DotBrush}'/>" +
                "    <TextBlock Grid.Column='1' Text='{Binding DisplayText}' Foreground='#F1F5F9' FontSize='12' TextTrimming='CharacterEllipsis' VerticalAlignment='Center'/>" +
                "  </Grid>" +
                "</DataTemplate>";

            string toggleXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='CheckBox'>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Foreground' Value='#F1F5F9'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='CheckBox'>" +
                "        <Border Background='Transparent' Padding='0,5.5'>" +
                "          <Grid>" +
                "            <Grid.ColumnDefinitions>" +
                "              <ColumnDefinition Width='*'/>" +
                "              <ColumnDefinition Width='Auto'/>" +
                "            </Grid.ColumnDefinitions>" +
                "            <ContentPresenter Grid.Column='0' VerticalAlignment='Center' Margin='0,0,12,0'/>" +
                "            <Grid Grid.Column='1' Width='40' Height='21' VerticalAlignment='Center'>" +
                "              <Border x:Name='Track' CornerRadius='10.5' Background='#2B3648' BorderBrush='#475569' BorderThickness='1'/>" +
                "              <Ellipse x:Name='Thumb' Width='15' Height='15' Fill='#E2E8F0' HorizontalAlignment='Left' Margin='3,0,0,0'/>" +
                "            </Grid>" +
                "          </Grid>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Track' Property='BorderBrush' Value='#64748B'/></Trigger>" +
                "          <Trigger Property='IsChecked' Value='True'>" +
                "            <Setter TargetName='Track' Property='Background' Value='#2563EB'/>" +
                "            <Setter TargetName='Track' Property='BorderBrush' Value='#3B82F6'/>" +
                "            <Setter TargetName='Thumb' Property='Fill' Value='#FFFFFF'/>" +
                "            <Setter TargetName='Thumb' Property='Margin' Value='22,0,0,0'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string compactToggleXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='CheckBox'>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='VerticalAlignment' Value='Center'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='CheckBox'>" +
                "        <Grid Width='36' Height='19' VerticalAlignment='Center'>" +
                "          <Border x:Name='Track' CornerRadius='9.5' Background='#2B3648' BorderBrush='#475569' BorderThickness='1'/>" +
                "          <Ellipse x:Name='Thumb' Width='13' Height='13' Fill='#E2E8F0' HorizontalAlignment='Left' Margin='3,0,0,0'/>" +
                "        </Grid>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Track' Property='BorderBrush' Value='#64748B'/></Trigger>" +
                "          <Trigger Property='IsChecked' Value='True'>" +
                "            <Setter TargetName='Track' Property='Background' Value='#2563EB'/>" +
                "            <Setter TargetName='Track' Property='BorderBrush' Value='#3B82F6'/>" +
                "            <Setter TargetName='Thumb' Property='Fill' Value='#FFFFFF'/>" +
                "            <Setter TargetName='Thumb' Property='Margin' Value='20,0,0,0'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string secondaryBtnXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='Button'>" +
                "  <Setter Property='Foreground' Value='#E2E8F0'/>" +
                "  <Setter Property='Background' Value='#212B3D'/>" +
                "  <Setter Property='BorderBrush' Value='#334155'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='FontSize' Value='11.8'/>" +
                "  <Setter Property='FontWeight' Value='Medium'/>" +
                "  <Setter Property='Padding' Value='12,7'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='Button'>" +
                "        <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='7' Padding='{TemplateBinding Padding}'>" +
                "          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='#2A374E'/><Setter TargetName='Bd' Property='BorderBrush' Value='#475569'/></Trigger>" +
                "          <Trigger Property='IsPressed' Value='True'><Setter TargetName='Bd' Property='Background' Value='#1B2434'/></Trigger>" +
                "          <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Bd' Property='Opacity' Value='0.35'/></Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string pillBtnXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='Button'>" +
                "  <Setter Property='Foreground' Value='#CBD5E1'/>" +
                "  <Setter Property='Background' Value='#1C2637'/>" +
                "  <Setter Property='BorderBrush' Value='#334155'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='FontSize' Value='11'/>" +
                "  <Setter Property='FontWeight' Value='Medium'/>" +
                "  <Setter Property='Padding' Value='11,5'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='Button'>" +
                "        <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='13' Padding='{TemplateBinding Padding}'>" +
                "          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='#26344B'/><Setter TargetName='Bd' Property='BorderBrush' Value='#3B82F6'/><Setter Property='Foreground' Value='#FFFFFF'/></Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string iconBtnXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='Button'>" +
                "  <Setter Property='Foreground' Value='#CBD5E1'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='BorderBrush' Value='Transparent'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='Width' Value='28'/>" +
                "  <Setter Property='Height' Value='28'/>" +
                "  <Setter Property='FontSize' Value='11'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='Button'>" +
                "        <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'>" +
                "          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='#2A374E'/><Setter TargetName='Bd' Property='BorderBrush' Value='#3B4C68'/><Setter Property='Foreground' Value='#FFFFFF'/></Trigger>" +
                "          <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Bd' Property='Opacity' Value='0.28'/></Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string dangerIconBtnXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='Button'>" +
                "  <Setter Property='Foreground' Value='#94A3B8'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='BorderBrush' Value='Transparent'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='Width' Value='26'/>" +
                "  <Setter Property='Height' Value='26'/>" +
                "  <Setter Property='FontSize' Value='11'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='Button'>" +
                "        <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'>" +
                "          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='#4A2229'/><Setter TargetName='Bd' Property='BorderBrush' Value='#B93434'/><Setter Property='Foreground' Value='#FECACA'/></Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string primaryBtnXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='Button'>" +
                "  <Setter Property='Foreground' Value='#FFFFFF'/>" +
                "  <Setter Property='Background' Value='#2563EB'/>" +
                "  <Setter Property='BorderBrush' Value='#3B82F6'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='FontSize' Value='12'/>" +
                "  <Setter Property='FontWeight' Value='SemiBold'/>" +
                "  <Setter Property='Padding' Value='14,7'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='Button'>" +
                "        <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='7' Padding='{TemplateBinding Padding}'>" +
                "          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='#3B82F6'/><Setter TargetName='Bd' Property='BorderBrush' Value='#60A5FA'/></Trigger>" +
                "          <Trigger Property='IsPressed' Value='True'><Setter TargetName='Bd' Property='Background' Value='#1D4ED8'/></Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string tabBtnXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='Button'>" +
                "  <Setter Property='Foreground' Value='#94A3B8'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='BorderBrush' Value='Transparent'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='FontSize' Value='12'/>" +
                "  <Setter Property='FontWeight' Value='SemiBold'/>" +
                "  <Setter Property='Padding' Value='8,7'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='Button'>" +
                "        <Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='7' Padding='{TemplateBinding Padding}'>" +
                "          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='#E2E8F0'/></Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string scrollViewerXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='ScrollViewer'>" +
                "  <Setter Property='HorizontalScrollBarVisibility' Value='Disabled'/>" +
                "  <Setter Property='VerticalScrollBarVisibility' Value='Auto'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ScrollViewer'>" +
                "        <Grid>" +
                "          <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>" +
                "          <ScrollContentPresenter Grid.Column='0' Margin='{TemplateBinding Padding}'/>" +
                "          <ScrollBar x:Name='PART_VerticalScrollBar' Grid.Column='1' Width='6' Margin='4,0,0,0' " +
                "                     Value='{TemplateBinding VerticalOffset}' Maximum='{TemplateBinding ScrollableHeight}' " +
                "                     ViewportSize='{TemplateBinding ViewportHeight}' Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'>" +
                "            <ScrollBar.Template><ControlTemplate TargetType='ScrollBar'><Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='#3B4A66' CornerRadius='3' Margin='1,0'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></ControlTemplate></ScrollBar.Template>" +
                "          </ScrollBar>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            string darkMenuXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ContextMenu'>" +
                "  <Setter Property='Background' Value='#182132'/><Setter Property='BorderBrush' Value='#334155'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Foreground' Value='#F1F5F9'/>" +
                "  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8' Padding='4'><StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/></Border></ControlTemplate></Setter.Value></Setter>" +
                "</Style>";

            string darkMenuItemXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='MenuItem'>" +
                "  <Setter Property='Foreground' Value='#F1F5F9'/><Setter Property='Background' Value='Transparent'/><Setter Property='FontSize' Value='12'/><Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'><Grid><Border x:Name='Bd' Background='{TemplateBinding Background}' CornerRadius='5' Padding='10,6'><Grid><Grid.ColumnDefinitions><ColumnDefinition Width='18'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions><TextBlock x:Name='Chk' Grid.Column='0' Text='\u2713' Foreground='#60A5FA' FontSize='11' FontWeight='Bold' VerticalAlignment='Center' Visibility='Collapsed'/><ContentPresenter Grid.Column='1' ContentSource='Header' VerticalAlignment='Center' RecognizesAccessKey='True'/><TextBlock x:Name='SubArrow' Grid.Column='2' Text='\u25B8' Foreground='#94A3B8' FontSize='10' Margin='14,0,0,0' VerticalAlignment='Center' Visibility='Collapsed'/></Grid></Border><Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='2' VerticalOffset='-4' IsOpen='{TemplateBinding IsSubmenuOpen}' AllowsTransparency='True' Focusable='False'><Border Background='#182132' BorderBrush='#334155' BorderThickness='1' CornerRadius='8' Padding='4'><StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/></Border></Popup></Grid><ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='Chk' Property='Visibility' Value='Visible'/></Trigger><Trigger Property='Role' Value='SubmenuHeader'><Setter TargetName='SubArrow' Property='Visibility' Value='Visible'/></Trigger><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Bd' Property='Background' Value='#253249'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>" +
                "</Style>";

            string darkMenuSepXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Separator'>" +
                "  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Border Height='1' Background='#2D3A50' Margin='6,4'/></ControlTemplate></Setter.Value></Setter>" +
                "</Style>";

            _darkComboBoxStyle = (Style)XamlReader.Parse(comboXaml);
            _darkComboBoxItemStyle = (Style)XamlReader.Parse(comboItemXaml);
            _choiceItemTemplate = (DataTemplate)XamlReader.Parse(choiceTemplateXaml);
            _simpleDotItemTemplate = (DataTemplate)XamlReader.Parse(simpleDotTemplateXaml);
            _toggleSwitchStyle = (Style)XamlReader.Parse(toggleXaml);
            _compactToggleStyle = (Style)XamlReader.Parse(compactToggleXaml);
            _secondaryButtonStyle = (Style)XamlReader.Parse(secondaryBtnXaml);
            _pillButtonStyle = (Style)XamlReader.Parse(pillBtnXaml);
            _iconButtonStyle = (Style)XamlReader.Parse(iconBtnXaml);
            _dangerIconButtonStyle = (Style)XamlReader.Parse(dangerIconBtnXaml);
            _primaryButtonStyle = (Style)XamlReader.Parse(primaryBtnXaml);
            _tabButtonStyle = (Style)XamlReader.Parse(tabBtnXaml);
            _darkScrollViewerStyle = (Style)XamlReader.Parse(scrollViewerXaml);
            _darkMenuStyle = (Style)XamlReader.Parse(darkMenuXaml);
            _darkMenuItemStyle = (Style)XamlReader.Parse(darkMenuItemXaml);
            _darkMenuSepStyle = (Style)XamlReader.Parse(darkMenuSepXaml);

            string darkToolTipXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='ToolTip'>" +
                "  <Setter Property='Background' Value='#1E293B'/>" +
                "  <Setter Property='Foreground' Value='#F1F5F9'/>" +
                "  <Setter Property='BorderBrush' Value='#334155'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='FontSize' Value='11.5'/>" +
                "  <Setter Property='Padding' Value='9,6'/>" +
                "  <Setter Property='HasDropShadow' Value='True'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ToolTip'>" +
                "        <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' " +
                "                BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6' Padding='{TemplateBinding Padding}' " +
                "                MaxWidth='270'>" +
                "          <TextBlock Text='{TemplateBinding Content}' Foreground='{TemplateBinding Foreground}' " +
                "                     FontSize='{TemplateBinding FontSize}' TextWrapping='Wrap'/>" +
                "        </Border>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            Style darkToolTipStyle = (Style)XamlReader.Parse(darkToolTipXaml);
            Resources.Add(typeof(ToolTip), darkToolTipStyle);
            ToolTipService.SetInitialShowDelay(this, 250);
            ToolTipService.SetShowDuration(this, 8000);
        }

        private static void SetTip(FrameworkElement el, string text)
        {
            if (el == null) return;
            ToolTipService.SetInitialShowDelay(el, 250);
            ToolTipService.SetShowDuration(el, 8000);
            el.ToolTip = text;
        }

        private static UIElement CreatePadlockIcon(bool locked, Brush stroke)
        {
            Canvas c = new Canvas { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            string shackleData = locked
                ? "M 4.2,6.5 L 4.2,4.6 A 2.8,2.8 0 0 1 9.8,4.6 L 9.8,6.5"
                : "M 4.2,6.5 L 4.2,4.2 A 2.8,2.8 0 0 1 9.4,3.1";
            c.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(shackleData),
                Stroke = stroke,
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
            Rectangle body = new Rectangle
            {
                Width = 8.4,
                Height = 6.2,
                RadiusX = 1.4,
                RadiusY = 1.4,
                Stroke = stroke,
                StrokeThickness = 1.35,
                Fill = locked ? CreateBrush(96, 165, 250, 55) : Brushes.Transparent
            };
            Canvas.SetLeft(body, 2.8);
            Canvas.SetTop(body, 6.2);
            c.Children.Add(body);
            return c;
        }

        private Border BuildLockBanner(out TextBlock textBlock, out Button unlockBtn, RoutedEventHandler onUnlock)
        {
            Border banner = new Border
            {
                Background = CreateBrush(23, 37, 66),
                BorderBrush = CreateBrush(50, 99, 184),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(11, 7, 9, 7),
                Margin = new Thickness(0, 0, 0, 9),
                Visibility = Visibility.Collapsed
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            UIElement icon = CreatePadlockIcon(true, _blueAccent);
            FrameworkElement iconFe = icon as FrameworkElement;
            if (iconFe != null) { iconFe.Margin = new Thickness(0, 0, 8, 0); iconFe.VerticalAlignment = VerticalAlignment.Center; }
            Grid.SetColumn(icon, 0);
            g.Children.Add(icon);

            textBlock = new TextBlock
            {
                FontSize = 11.3,
                FontWeight = FontWeights.Medium,
                Foreground = CreateBrush(219, 234, 254),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(textBlock, 1);
            g.Children.Add(textBlock);

            unlockBtn = new Button
            {
                Style = _secondaryButtonStyle,
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            unlockBtn.Click += onUnlock;
            Grid.SetColumn(unlockBtn, 2);
            g.Children.Add(unlockBtn);

            banner.Child = g;
            return banner;
        }

        private void BuildLayout()
        {
            Grid root = new Grid();
            root.Margin = new Thickness(18, 14, 18, 10);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4-Tab Bar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Content
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Slim footer

            UIElement header = BuildCompactHeader();
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            UIElement tabBar = BuildSegmentedTabBar();
            Grid.SetRow(tabBar, 1);
            root.Children.Add(tabBar);

            Grid tabHost = new Grid();
            tabHost.Margin = new Thickness(0, 0, 0, 8);
            _panelOutputs = BuildOutputsTab();
            _panelMics = BuildMicsTab();
            _panelRules = BuildRulesTab();
            _panelSettings = BuildSettingsTab();
            tabHost.Children.Add(_panelOutputs);
            tabHost.Children.Add(_panelMics);
            tabHost.Children.Add(_panelRules);
            tabHost.Children.Add(_panelSettings);
            Grid.SetRow(tabHost, 2);
            root.Children.Add(tabHost);

            UIElement footer = BuildSlimFooter();
            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            Content = root;
        }

        private UIElement BuildCompactHeader()
        {
            Grid header = new Grid();
            header.Margin = new Thickness(2, 0, 2, 13);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border badge = new Border();
            badge.Width = 38;
            badge.Height = 38;
            badge.CornerRadius = new CornerRadius(10);
            badge.Margin = new Thickness(0, 0, 12, 0);
            LinearGradientBrush badgeGrad = new LinearGradientBrush();
            badgeGrad.StartPoint = new Point(0, 0);
            badgeGrad.EndPoint = new Point(1, 1);
            badgeGrad.GradientStops.Add(new GradientStop(Color.FromRgb(15, 23, 42), 0.0));
            badgeGrad.GradientStops.Add(new GradientStop(Color.FromRgb(29, 78, 216), 0.58));
            badgeGrad.GradientStops.Add(new GradientStop(Color.FromRgb(13, 148, 136), 1.0));
            badge.Background = badgeGrad;
            badge.BorderBrush = CreateBrush(96, 165, 250, 90);
            badge.BorderThickness = new Thickness(1);
            badge.Child = CreateHeaderHeadsetGlyph();
            Grid.SetColumn(badge, 0);
            header.Children.Add(badge);

            StackPanel titleStack = new StackPanel();
            titleStack.VerticalAlignment = VerticalAlignment.Center;
            titleStack.Margin = new Thickness(0, 0, 10, 0);

            TextBlock title = new TextBlock();
            title.Text = "AutoAudioSwitcher";
            title.FontSize = 18;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = _textPrimary;

            WrapPanel statusLine = new WrapPanel();
            statusLine.Margin = new Thickness(0, 2, 0, 0);

            StackPanel outGroup = new StackPanel();
            outGroup.Orientation = Orientation.Horizontal;
            outGroup.Margin = new Thickness(0, 0, 10, 0);
            _headerStatusDot = new Ellipse { Width = 7, Height = 7, Fill = _greenBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
            _headerStatusText = new TextBlock { FontSize = 11.2, Foreground = _textSecondary, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 225 };
            outGroup.Children.Add(_headerStatusDot);
            outGroup.Children.Add(_headerStatusText);
            statusLine.Children.Add(outGroup);

            _headerMicStatusGroup = new StackPanel();
            _headerMicStatusGroup.Orientation = Orientation.Horizontal;
            _headerMicStatusGroup.Visibility = Visibility.Collapsed;
            _headerMicDot = new Ellipse { Width = 6.5, Height = 6.5, Fill = _tealBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
            _headerMicText = new TextBlock { FontSize = 11.0, Foreground = _textMuted, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 175 };
            _headerMicStatusGroup.Children.Add(_headerMicDot);
            _headerMicStatusGroup.Children.Add(_headerMicText);
            statusLine.Children.Add(_headerMicStatusGroup);

            titleStack.Children.Add(title);
            titleStack.Children.Add(statusLine);
            Grid.SetColumn(titleStack, 1);
            header.Children.Add(titleStack);

            StackPanel autoStack = new StackPanel();
            autoStack.Orientation = Orientation.Horizontal;
            autoStack.VerticalAlignment = VerticalAlignment.Center;

            _headerAutoLabel = new TextBlock { Text = "Auto", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = _textSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            _chkMasterAuto = new CheckBox { Style = _compactToggleStyle };
            _chkMasterAuto.Click += delegate
            {
                _currentConfig.AutoSwitchEnabled = (_chkMasterAuto.IsChecked == true);
                TriggerAutoSave();
                UpdateLiveStatus(_lastOutEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !_currentConfig.AutoSwitchEnabled);
            };
            autoStack.Children.Add(_headerAutoLabel);
            autoStack.Children.Add(_chkMasterAuto);
            Grid.SetColumn(autoStack, 2);
            header.Children.Add(autoStack);

            return header;
        }

        private UIElement CreateHeaderHeadsetGlyph()
        {
            Canvas c = new Canvas { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Shapes.Path arc = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 3.5,12 A 7.5,7.5 0 0 1 18.5,12"), Stroke = Brushes.White, StrokeThickness = 2.0, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            c.Children.Add(arc);
            Rectangle lc = new Rectangle { Width = 3.8, Height = 6.8, RadiusX = 1.6, RadiusY = 1.6, Fill = Brushes.White }; Canvas.SetLeft(lc, 2.2); Canvas.SetTop(lc, 10.8); c.Children.Add(lc);
            Rectangle rc = new Rectangle { Width = 3.8, Height = 6.8, RadiusX = 1.6, RadiusY = 1.6, Fill = Brushes.White }; Canvas.SetLeft(rc, 16.0); Canvas.SetTop(rc, 10.8); c.Children.Add(rc);
            Brush wb = CreateBrush(94, 234, 212);
            c.Children.Add(new Line { X1 = 8.6, Y1 = 12.6, X2 = 8.6, Y2 = 16.2, Stroke = wb, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            c.Children.Add(new Line { X1 = 11.0, Y1 = 11.2, X2 = 11.0, Y2 = 17.6, Stroke = wb, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            c.Children.Add(new Line { X1 = 13.4, Y1 = 12.6, X2 = 13.4, Y2 = 16.2, Stroke = wb, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            return c;
        }

        private UIElement BuildSegmentedTabBar()
        {
            Border bar = new Border { Background = _bgTabBar, BorderBrush = _borderCard, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 12) };
            Grid grid = new Grid();
            for (int i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _tabBtnOutputs = new Button { Style = _tabButtonStyle };
            _tabBtnOutputs.Click += delegate { SelectTab("outputs"); };
            Grid.SetColumn(_tabBtnOutputs, 0);
            grid.Children.Add(_tabBtnOutputs);

            _tabBtnMics = new Button { Style = _tabButtonStyle, Margin = new Thickness(3, 0, 0, 0) };
            _tabBtnMics.Click += delegate { SelectTab("mics"); };
            Grid.SetColumn(_tabBtnMics, 1);
            grid.Children.Add(_tabBtnMics);

            _tabBtnRules = new Button { Style = _tabButtonStyle, Margin = new Thickness(3, 0, 3, 0) };
            _tabBtnRules.Click += delegate { SelectTab("rules"); };
            Grid.SetColumn(_tabBtnRules, 2);
            grid.Children.Add(_tabBtnRules);

            _tabBtnSettings = new Button { Style = _tabButtonStyle };
            _tabBtnSettings.Click += delegate { SelectTab("settings"); };
            Grid.SetColumn(_tabBtnSettings, 3);
            grid.Children.Add(_tabBtnSettings);

            bar.Child = grid;
            return bar;
        }

        private Border CreateCard(Thickness margin, Thickness padding)
        {
            return new Border { Background = _bgCard, BorderBrush = _borderCard, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Margin = margin, Padding = padding };
        }

        private Grid BuildOutputsTab()
        {
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // explainer
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // lock banner
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _outExplainer = new TextBlock { FontSize = 12, Foreground = _textSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 10) };
            Grid.SetRow(_outExplainer, 0);
            root.Children.Add(_outExplainer);

            _outLockBanner = BuildLockBanner(out _outLockBannerText, out _btnOutUnlock, delegate { UnlockDevice(false); });
            Grid.SetRow(_outLockBanner, 1);
            root.Children.Add(_outLockBanner);

            ScrollViewer sv = new ScrollViewer { Style = _darkScrollViewerStyle };
            _outListPanel = new StackPanel();
            sv.Content = _outListPanel;
            Grid.SetRow(sv, 2);
            root.Children.Add(sv);

            Grid actionRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _btnToggleAddOut = new Button { Style = _secondaryButtonStyle, Padding = new Thickness(14, 7, 14, 7) };
            _btnToggleAddOut.Click += delegate
            {
                _addOutPanelExpanded = !_addOutPanelExpanded;
                if (_addOutPanelExpanded) PopulateAllSelectors();
                UpdateCollapsibles();
            };
            Grid.SetColumn(_btnToggleAddOut, 0);
            actionRow.Children.Add(_btnToggleAddOut);

            _btnRefreshOut = new Button { Content = "\u21BB", Style = _iconButtonStyle, Width = 32, Height = 32, FontSize = 14 };
            _btnRefreshOut.Click += BtnRefresh_Click;
            Grid.SetColumn(_btnRefreshOut, 2);
            actionRow.Children.Add(_btnRefreshOut);

            Grid.SetRow(actionRow, 3);
            root.Children.Add(actionRow);

            _addOutPanel = BuildAddDevicePanel(
                out _lblAddOutDev, out _cbAddOutDev, out _lblAddOutMode, out _cbAddOutMode,
                out _btnAddOutCancel, out _btnAddOutConfirm,
                delegate { _addOutPanelExpanded = false; UpdateCollapsibles(); },
                delegate { AddPriorityDevice(false); });
            Grid.SetRow(_addOutPanel, 4);
            root.Children.Add(_addOutPanel);

            return root;
        }

        private Grid BuildMicsTab()
        {
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Auto-switch mic header card
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // lock banner
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border topCard = CreateCard(new Thickness(0, 0, 0, 10), new Thickness(14, 9, 14, 10));
            StackPanel topStack = new StackPanel();
            _chkAutoSwitchMic = CreateSimpleToggle(out _chkAutoSwitchMicTitle);
            _chkAutoSwitchMic.Click += delegate
            {
                _currentConfig.AutoSwitchMic = (_chkAutoSwitchMic.IsChecked == true);
                UpdateCollapsibles();
                RenderMicList();
                TriggerAutoSave();
                UpdateLiveStatus(_lastOutEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !_currentConfig.AutoSwitchEnabled);
            };
            _micExplainer = new TextBlock { FontSize = 11.2, Foreground = _textMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            topStack.Children.Add(_chkAutoSwitchMic);
            topStack.Children.Add(_micExplainer);
            topCard.Child = topStack;
            Grid.SetRow(topCard, 0);
            root.Children.Add(topCard);

            _micLockBanner = BuildLockBanner(out _micLockBannerText, out _btnMicUnlock, delegate { UnlockDevice(true); });
            Grid.SetRow(_micLockBanner, 1);
            root.Children.Add(_micLockBanner);

            _micListScroll = new ScrollViewer { Style = _darkScrollViewerStyle };
            _micListPanel = new StackPanel();
            _micListScroll.Content = _micListPanel;
            Grid.SetRow(_micListScroll, 2);
            root.Children.Add(_micListScroll);

            Grid actionRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _btnToggleAddMic = new Button { Style = _secondaryButtonStyle, Padding = new Thickness(14, 7, 14, 7) };
            _btnToggleAddMic.Click += delegate
            {
                _addMicPanelExpanded = !_addMicPanelExpanded;
                if (_addMicPanelExpanded) PopulateAllSelectors();
                UpdateCollapsibles();
            };
            Grid.SetColumn(_btnToggleAddMic, 0);
            actionRow.Children.Add(_btnToggleAddMic);

            _btnRefreshMic = new Button { Content = "\u21BB", Style = _iconButtonStyle, Width = 32, Height = 32, FontSize = 14 };
            _btnRefreshMic.Click += BtnRefresh_Click;
            Grid.SetColumn(_btnRefreshMic, 2);
            actionRow.Children.Add(_btnRefreshMic);

            Grid.SetRow(actionRow, 3);
            root.Children.Add(actionRow);

            _addMicPanel = BuildAddDevicePanel(
                out _lblAddMicDev, out _cbAddMicDev, out _lblAddMicMode, out _cbAddMicMode,
                out _btnAddMicCancel, out _btnAddMicConfirm,
                delegate { _addMicPanelExpanded = false; UpdateCollapsibles(); },
                delegate { AddPriorityDevice(true); });
            Grid.SetRow(_addMicPanel, 4);
            root.Children.Add(_addMicPanel);

            return root;
        }

        private Border BuildAddDevicePanel(
            out TextBlock lblDev, out ComboBox cbDev,
            out TextBlock lblMode, out ComboBox cbMode,
            out Button btnCancel, out Button btnConfirm,
            RoutedEventHandler onCancel, RoutedEventHandler onConfirm)
        {
            Border panel = CreateCard(new Thickness(0, 9, 0, 0), new Thickness(14, 12, 14, 12));
            StackPanel stack = new StackPanel();

            Grid row1 = new Grid();
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });

            StackPanel devCol = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            lblDev = CreateFieldLabel("");
            cbDev = CreateDarkComboBox();
            cbDev.Margin = new Thickness(0, 4, 0, 0);
            devCol.Children.Add(lblDev);
            devCol.Children.Add(cbDev);
            Grid.SetColumn(devCol, 0);
            row1.Children.Add(devCol);

            StackPanel modeCol = new StackPanel();
            lblMode = CreateFieldLabel("");
            cbMode = CreateDarkComboBox();
            cbMode.Margin = new Thickness(0, 4, 0, 0);
            modeCol.Children.Add(lblMode);
            modeCol.Children.Add(cbMode);
            Grid.SetColumn(modeCol, 1);
            row1.Children.Add(modeCol);

            stack.Children.Add(row1);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            btnCancel = new Button { Style = _secondaryButtonStyle, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 7, 0) };
            btnCancel.Click += onCancel;
            btnConfirm = new Button { Style = _primaryButtonStyle, Padding = new Thickness(14, 6, 14, 6) };
            btnConfirm.Click += onConfirm;
            btns.Children.Add(btnCancel);
            btns.Children.Add(btnConfirm);
            stack.Children.Add(btns);

            panel.Child = stack;
            return panel;
        }

        private Grid BuildRulesTab()
        {
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2-pill scope selector
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // explainer
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1-click template pills
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Clean 2-pill scope selector (Outputs | Microphones)
            Border scopeBar = new Border
            {
                Background = _bgTabBar,
                BorderBrush = _borderCard,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 10)
            };
            StackPanel scopeStack = new StackPanel { Orientation = Orientation.Horizontal };
            _btnScopeOutputs = new Button { Style = _tabButtonStyle, Padding = new Thickness(14, 5, 14, 5), FontSize = 11.5 };
            _btnScopeOutputs.Click += delegate { SetRulesScope(false); };
            _btnScopeMics = new Button { Style = _tabButtonStyle, Padding = new Thickness(14, 5, 14, 5), FontSize = 11.5, Margin = new Thickness(3, 0, 0, 0) };
            _btnScopeMics.Click += delegate { SetRulesScope(true); };
            scopeStack.Children.Add(_btnScopeOutputs);
            scopeStack.Children.Add(_btnScopeMics);
            scopeBar.Child = scopeStack;
            Grid.SetRow(scopeBar, 0);
            root.Children.Add(scopeBar);

            _rulesExplainer = new TextBlock { FontSize = 11.8, Foreground = _textSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 9) };
            Grid.SetRow(_rulesExplainer, 1);
            root.Children.Add(_rulesExplainer);

            _templatePillsRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            _btnTplPrimary = new Button { Style = _pillButtonStyle, Margin = new Thickness(0, 0, 8, 0) };
            _btnTplPrimary.Click += BtnTemplatePrimary_Click;
            _btnTplSecondary = new Button { Style = _pillButtonStyle };
            _btnTplSecondary.Click += BtnTemplateSecondary_Click;
            _templatePillsRow.Children.Add(_btnTplPrimary);
            _templatePillsRow.Children.Add(_btnTplSecondary);
            Grid.SetRow(_templatePillsRow, 2);
            root.Children.Add(_templatePillsRow);

            ScrollViewer sv = new ScrollViewer { Style = _darkScrollViewerStyle };
            _rulesListPanel = new StackPanel();
            sv.Content = _rulesListPanel;
            Grid.SetRow(sv, 3);
            root.Children.Add(sv);

            Grid actionRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            _btnToggleRuleBuilder = new Button { Style = _secondaryButtonStyle, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 7, 14, 7) };
            _btnToggleRuleBuilder.Click += delegate
            {
                _ruleBuilderExpanded = !_ruleBuilderExpanded;
                if (_ruleBuilderExpanded) PopulateRuleBuilderSelectors();
                UpdateCollapsibles();
            };
            actionRow.Children.Add(_btnToggleRuleBuilder);
            Grid.SetRow(actionRow, 4);
            root.Children.Add(actionRow);

            _ruleBuilderPanel = CreateCard(new Thickness(0, 9, 0, 0), new Thickness(14, 12, 14, 12));
            StackPanel bStack = new StackPanel();

            Grid row1 = new Grid();
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });

            StackPanel targetCol = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            _lblRuleTarget = CreateFieldLabel("");
            _cbRuleTarget = CreateDarkComboBox();
            _cbRuleTarget.Margin = new Thickness(0, 4, 0, 0);
            targetCol.Children.Add(_lblRuleTarget);
            targetCol.Children.Add(_cbRuleTarget);
            Grid.SetColumn(targetCol, 0);
            row1.Children.Add(targetCol);

            StackPanel typeCol = new StackPanel();
            _lblRuleType = CreateFieldLabel("");
            _cbRuleType = CreateDarkComboBox();
            _cbRuleType.ItemTemplate = _simpleDotItemTemplate;
            _cbRuleType.Margin = new Thickness(0, 4, 0, 0);
            typeCol.Children.Add(_lblRuleType);
            typeCol.Children.Add(_cbRuleType);
            Grid.SetColumn(typeCol, 1);
            row1.Children.Add(typeCol);
            bStack.Children.Add(row1);

            Grid row2 = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel refCol = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            _lblRuleRef = CreateFieldLabel("");
            _cbRuleRef = CreateDarkComboBox();
            _cbRuleRef.Margin = new Thickness(0, 4, 0, 0);
            refCol.Children.Add(_lblRuleRef);
            refCol.Children.Add(_cbRuleRef);
            Grid.SetColumn(refCol, 0);
            row2.Children.Add(refCol);

            _btnRuleCancel = new Button { Style = _secondaryButtonStyle, Height = 32, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Bottom };
            _btnRuleCancel.Click += delegate { _ruleBuilderExpanded = false; UpdateCollapsibles(); };
            Grid.SetColumn(_btnRuleCancel, 1);
            row2.Children.Add(_btnRuleCancel);

            _btnRuleConfirm = new Button { Style = _primaryButtonStyle, Height = 32, Padding = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Bottom };
            _btnRuleConfirm.Click += BtnAddRule_Click;
            Grid.SetColumn(_btnRuleConfirm, 2);
            row2.Children.Add(_btnRuleConfirm);

            bStack.Children.Add(row2);
            _ruleBuilderPanel.Child = bStack;
            Grid.SetRow(_ruleBuilderPanel, 5);
            root.Children.Add(_ruleBuilderPanel);

            return root;
        }

        private ScrollViewer BuildSettingsTab()
        {
            ScrollViewer sv = new ScrollViewer { Style = _darkScrollViewerStyle };
            StackPanel stack = new StackPanel();

            Border card = CreateCard(new Thickness(0, 0, 0, 10), new Thickness(16, 11, 16, 11));
            StackPanel sStack = new StackPanel();

            _chkStartup = CreateSimpleToggle(out _chkStartupTitle);
            _chkStartup.Click += delegate { TriggerAutoSave(); };
            sStack.Children.Add(_chkStartup);
            sStack.Children.Add(CreateHairline());

            _chkSwitchComm = CreateSimpleToggle(out _chkSwitchCommTitle);
            _chkSwitchComm.Click += delegate
            {
                _currentConfig.SwitchCommunications = (_chkSwitchComm.IsChecked == true);
                TriggerAutoSave();
            };
            sStack.Children.Add(_chkSwitchComm);
            sStack.Children.Add(CreateHairline());

            Grid hkRow = new Grid { Margin = new Thickness(0, 7, 0, 7) };
            hkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
            _lblHotkey = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = _textPrimary, VerticalAlignment = VerticalAlignment.Center };
            _cbHotkey = CreateDarkComboBox();
            _cbHotkey.Height = 30;
            _cbHotkey.ItemTemplate = _simpleDotItemTemplate;
            _cbHotkey.SelectionChanged += CbHotkey_SelectionChanged;
            Grid.SetColumn(_lblHotkey, 0);
            Grid.SetColumn(_cbHotkey, 1);
            hkRow.Children.Add(_lblHotkey);
            hkRow.Children.Add(_cbHotkey);
            sStack.Children.Add(hkRow);
            sStack.Children.Add(CreateHairline());

            _chkNotify = CreateSimpleToggle(out _chkNotifyTitle);
            _chkNotify.Click += delegate
            {
                _currentConfig.ShowSwitchNotifications = (_chkNotify.IsChecked == true);
                TriggerAutoSave();
            };
            sStack.Children.Add(_chkNotify);
            sStack.Children.Add(CreateHairline());

            Grid langRow = new Grid { Margin = new Thickness(0, 7, 0, 4) };
            langRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            langRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
            _lblLanguage = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = _textPrimary, VerticalAlignment = VerticalAlignment.Center };
            _cbLanguage = CreateDarkComboBox();
            _cbLanguage.Height = 30;
            _cbLanguage.ItemTemplate = _simpleDotItemTemplate;
            _cbLanguage.SelectionChanged += CbLanguage_SelectionChanged;
            Grid.SetColumn(_lblLanguage, 0);
            Grid.SetColumn(_cbLanguage, 1);
            langRow.Children.Add(_lblLanguage);
            langRow.Children.Add(_cbLanguage);
            sStack.Children.Add(langRow);

            card.Child = sStack;
            stack.Children.Add(card);

            Border advCard = CreateCard(new Thickness(0, 0, 0, 4), new Thickness(14, 10, 14, 10));
            StackPanel advStack = new StackPanel();

            _btnToggleAdvanced = new Button
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(2),
                Template = CreateFlatButtonTemplate()
            };
            StackPanel advHdr = new StackPanel { Orientation = Orientation.Horizontal };
            _advArrow = new TextBlock { Text = "\u25B8", FontSize = 12, Foreground = _textSecondary, Width = 16, VerticalAlignment = VerticalAlignment.Center };
            _advTitle = new TextBlock { FontSize = 12.2, FontWeight = FontWeights.SemiBold, Foreground = _textSecondary, VerticalAlignment = VerticalAlignment.Center };
            advHdr.Children.Add(_advArrow);
            advHdr.Children.Add(_advTitle);
            _btnToggleAdvanced.Content = advHdr;
            _btnToggleAdvanced.Click += delegate { _advancedExpanded = !_advancedExpanded; UpdateCollapsibles(); };
            advStack.Children.Add(_btnToggleAdvanced);

            _advancedPanel = new Border { Margin = new Thickness(0, 8, 0, 2) };
            StackPanel advBody = new StackPanel();
            advBody.Children.Add(CreateHairline());
            _chkAutoResetPinned = CreateToggleWithDesc(out _chkAutoResetPinnedTitle, out _chkAutoResetPinnedDesc);
            _chkAutoResetPinned.Margin = new Thickness(0, 4, 0, 8);
            _chkAutoResetPinned.Click += delegate
            {
                _currentConfig.AutoResetPinnedApps = (_chkAutoResetPinned.IsChecked == true);
                TriggerAutoSave();
            };
            advBody.Children.Add(_chkAutoResetPinned);

            StackPanel advBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            _btnResetAppsNow = new Button { Style = _secondaryButtonStyle, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
            _btnResetAppsNow.Click += delegate { if (_onResetPinnedApps != null) _onResetPinnedApps(); };
            _btnOpenConfigDir = new Button { Style = _secondaryButtonStyle, Padding = new Thickness(12, 6, 12, 6) };
            _btnOpenConfigDir.Click += delegate { OpenConfigFolder(); };
            advBtns.Children.Add(_btnResetAppsNow);
            advBtns.Children.Add(_btnOpenConfigDir);
            advBody.Children.Add(advBtns);

            _advancedPanel.Child = advBody;
            advStack.Children.Add(_advancedPanel);
            advCard.Child = advStack;
            stack.Children.Add(advCard);

            sv.Content = stack;
            return sv;
        }

        private static ControlTemplate CreateFlatButtonTemplate()
        {
            return (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
                "  <Border Background='Transparent' Padding='{TemplateBinding Padding}'><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Left'/></Border>" +
                "</ControlTemplate>");
        }

        private UIElement BuildSlimFooter()
        {
            Border bar = new Border { BorderBrush = _borderCard, BorderThickness = new Thickness(0, 1, 0, 0), Height = 28, Padding = new Thickness(2, 6, 2, 0) };
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _footerStatusText = new TextBlock { FontSize = 11, Foreground = _textMuted, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            Grid.SetColumn(_footerStatusText, 0);
            footer.Children.Add(_footerStatusText);

            _footerPathText = new TextBlock { FontSize = 10.8, Foreground = _blueAccent, Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            _footerPathText.MouseLeftButtonUp += delegate { OpenConfigFolder(); };
            Grid.SetColumn(_footerPathText, 1);
            footer.Children.Add(_footerPathText);

            bar.Child = footer;
            return bar;
        }

        private Border CreateHairline()
        {
            return new Border { Height = 1, Background = CreateBrush(33, 43, 60), Margin = new Thickness(0, 1, 0, 1) };
        }

        private TextBlock CreateFieldLabel(string text)
        {
            return new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.Medium, Foreground = _textSecondary };
        }

        private ComboBox CreateDarkComboBox()
        {
            return new ComboBox { Height = 32, Style = _darkComboBoxStyle, ItemContainerStyle = _darkComboBoxItemStyle, ItemTemplate = _choiceItemTemplate };
        }

        private CheckBox CreateSimpleToggle(out TextBlock titleBlock)
        {
            CheckBox chk = new CheckBox { Style = _toggleSwitchStyle };
            titleBlock = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = _textPrimary };
            chk.Content = titleBlock;
            return chk;
        }

        private CheckBox CreateToggleWithDesc(out TextBlock titleBlock, out TextBlock descBlock)
        {
            CheckBox chk = new CheckBox { Style = _toggleSwitchStyle };
            StackPanel content = new StackPanel();
            titleBlock = new TextBlock { FontSize = 12.0, FontWeight = FontWeights.Medium, Foreground = _textPrimary };
            descBlock = new TextBlock { FontSize = 10.5, Foreground = _textMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
            content.Children.Add(titleBlock);
            content.Children.Add(descBlock);
            chk.Content = content;
            return chk;
        }

        private void SetRulesScope(bool isMic)
        {
            _rulesScopeIsMic = isMic;
            ApplyTabButtonVisual(_btnScopeOutputs, !isMic);
            ApplyTabButtonVisual(_btnScopeMics, isMic);
            List<ConditionalRule> rules = GetActiveRulesList();
            _ruleBuilderExpanded = (rules == null || rules.Count == 0);
            ApplyRulesScopeLabels();
            PopulateRuleBuilderSelectors();
            RenderRulesList();
            UpdateCollapsibles();
        }

        private void ApplyRulesScopeLabels()
        {
            if (_rulesScopeIsMic)
            {
                _rulesExplainer.Text = L(
                    "Excepciones opcionales para decidir cu\u00E1ndo un micr\u00F3fono puede interrumpir a otro.",
                    "Optional exceptions controlling when one microphone may interrupt another.");
                _btnTplPrimary.Content = L("No interrumpir micro de respaldo", "Don't interrupt fallback mic");
                _btnTplSecondary.Content = L("Solo cambiar desde otro micro", "Only switch from other mic");
                _lblRuleTarget.Text = L("Micr\u00F3fono", "Microphone");
            }
            else
            {
                _rulesExplainer.Text = L(
                    "Excepciones opcionales para decidir cu\u00E1ndo una salida puede interrumpir a otra.",
                    "Optional exceptions controlling when one output may interrupt another.");
                _btnTplPrimary.Content = L("No interrumpir altavoces", "Don't interrupt speakers");
                _btnTplSecondary.Content = L("Solo cambiar desde otros cascos", "Only switch from other headset");
                _lblRuleTarget.Text = L("Dispositivo", "Device");
            }
        }

        private void UpdateCollapsibles()
        {
            _addOutPanel.Visibility = _addOutPanelExpanded ? Visibility.Visible : Visibility.Collapsed;
            _addMicPanel.Visibility = _addMicPanelExpanded ? Visibility.Visible : Visibility.Collapsed;
            _ruleBuilderPanel.Visibility = _ruleBuilderExpanded ? Visibility.Visible : Visibility.Collapsed;
            _advancedPanel.Visibility = _advancedExpanded ? Visibility.Visible : Visibility.Collapsed;
            _advArrow.Text = _advancedExpanded ? "\u25BE" : "\u25B8";

            bool hasOutLock = HasLock(_currentConfig.LockedOutputDeviceId, _currentConfig.LockedOutputNameFallback);
            if (hasOutLock)
            {
                string lockName = ShortenHuman(!string.IsNullOrEmpty(_currentConfig.LockedOutputNameFallback)
                    ? _currentConfig.LockedOutputNameFallback : _currentConfig.LockedOutputDeviceId);
                _outLockBannerText.Text = Loc.F("lock.output_banner", lockName);
                _btnOutUnlock.Content = Loc.T("lock.unlock");
                SetTip(_btnOutUnlock, Loc.T("lock.unpin_tooltip"));
                _outLockBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _outLockBanner.Visibility = Visibility.Collapsed;
            }

            bool hasMicLock = HasLock(_currentConfig.LockedMicDeviceId, _currentConfig.LockedMicNameFallback);
            if (hasMicLock)
            {
                string lockName = ShortenHuman(!string.IsNullOrEmpty(_currentConfig.LockedMicNameFallback)
                    ? _currentConfig.LockedMicNameFallback : _currentConfig.LockedMicDeviceId);
                _micLockBannerText.Text = Loc.F("lock.mic_banner", lockName);
                _btnMicUnlock.Content = Loc.T("lock.unlock");
                SetTip(_btnMicUnlock, Loc.T("lock.unpin_tooltip"));
                _micLockBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _micLockBanner.Visibility = Visibility.Collapsed;
            }

            _micListScroll.Opacity = (_chkAutoSwitchMic.IsChecked == true || hasMicLock) ? 1.0 : 0.65;

            List<PriorityDeviceRule> scopeDevs = GetActivePriorityList();
            _templatePillsRow.Visibility = (scopeDevs != null && scopeDevs.Count >= 2) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyAllTooltips()
        {
            SetTip(_chkMasterAuto, L("Activa o pausa el cambio autom\u00E1tico de audio.", "Turn automatic audio switching on or off."));
            SetTip(_tabBtnOutputs, L("Gestiona el orden de prioridad de tus altavoces y auriculares.", "Manage priority order for your speakers and headphones."));
            SetTip(_tabBtnMics, L("Gestiona el orden de prioridad de tus micr\u00F3fonos.", "Manage priority order for your microphones."));
            SetTip(_tabBtnRules, L("Define excepciones sobre cu\u00E1ndo un dispositivo puede interrumpir a otro.", "Define exceptions for when one device may interrupt another."));
            SetTip(_tabBtnSettings, L("Inicio con Windows, atajo global, notificaciones e idioma.", "Startup, global hotkey, notifications, and language."));

            SetTip(_btnToggleAddOut, L("A\u00F1ade una nueva salida de audio a la lista.", "Add a new audio output to the list."));
            SetTip(_btnRefreshOut, L("Reescanear salidas, micr\u00F3fonos y receptores USB 2.4 GHz.", "Rescan Windows audio devices and 2.4 GHz USB receivers."));
            SetTip(_chkAutoSwitchMic, L("Cambia autom\u00E1ticamente el micr\u00F3fono predeterminado seg\u00FAn la lista.", "Automatically switch the default microphone using this list."));
            SetTip(_btnToggleAddMic, L("A\u00F1ade un micr\u00F3fono a la lista de prioridad.", "Add a microphone to the priority list."));
            SetTip(_btnRefreshMic, L("Reescanear salidas, micr\u00F3fonos y receptores USB 2.4 GHz.", "Rescan Windows audio devices and 2.4 GHz USB receivers."));

            SetTip(_btnScopeOutputs, L("Ver o editar reglas de salidas de audio.", "View or edit audio output rules."));
            SetTip(_btnScopeMics, L("Ver o editar reglas de micr\u00F3fonos.", "View or edit microphone rules."));
            SetTip(_btnTplPrimary, L("Crea en un clic una regla para proteger el dispositivo de respaldo.", "One-click rule to avoid interrupting your fallback device."));
            SetTip(_btnTplSecondary, L("Crea en un clic una regla para cambiar solo desde otro dispositivo.", "One-click rule to switch only when another device is active."));
            SetTip(_btnToggleRuleBuilder, L("Crear una nueva regla condicional personalizada.", "Create a new custom conditional rule."));

            SetTip(_chkStartup, L("Inicia AutoAudioSwitcher minimizado en la bandeja al encender el PC.", "Launch AutoAudioSwitcher minimized to the tray at sign-in."));
            SetTip(_chkSwitchComm, L("Cambia tambi\u00E9n el dispositivo de comunicaciones usado por Discord y llamadas.", "Also update the communications endpoint used by Discord and calls."));
            SetTip(_cbHotkey, L("Atajo global para alternar manualmente entre las dos primeras salidas.", "Global shortcut to toggle manually between your top two outputs."));
            SetTip(_chkNotify, L("Muestra un aviso breve al cambiar autom\u00E1ticamente de salida o micr\u00F3fono.", "Show a brief notification when output or microphone switches."));
            SetTip(_cbLanguage, L("Cambia al instante el idioma de la ventana, bandeja y CLI.", "Switch window, tray menu, and CLI language immediately."));
            SetTip(_btnToggleAdvanced, L("Opciones de mantenimiento para apps fijadas y config.ini.", "Maintenance options for pinned apps and config.ini."));
            SetTip(_chkAutoResetPinned, L("Libera aplicaciones atadas a una salida en el mezclador de Windows al cambiar.", "Clear per-app pinned outputs in Windows volume mixer when switching."));
            SetTip(_btnResetAppsNow, L("Borra ahora todas las asignaciones de salida fijadas por aplicaci\u00F3n.", "Clear all per-app pinned audio assignments right now."));
            SetTip(_btnOpenConfigDir, L("Abre la carpeta donde se guarda config.ini.", "Open the folder containing config.ini."));
            SetTip(_footerPathText, L("Abrir la ubicaci\u00F3n de config.ini.", "Open config.ini location."));
        }

        private void ApplyLanguageToUi()
        {
            bool prevSup = _suppressAutoSave;
            _suppressAutoSave = true;
            try
            {
                _headerAutoLabel.Text = "Auto";

                _tabBtnOutputs.Content = Loc.T("tab.outputs");
                _tabBtnMics.Content = Loc.T("tab.mics");
                _tabBtnRules.Content = L("Reglas", "Rules");
                _tabBtnSettings.Content = L("Ajustes", "Settings");

                // Outputs tab
                _outExplainer.Text = L(
                    "El sonido pasa autom\u00E1ticamente al primer dispositivo encendido, de arriba a abajo.",
                    "Audio automatically goes to the first powered-on device, from top to bottom.");
                _btnToggleAddOut.Content = L("+ A\u00F1adir salida", "+ Add output");
                _btnRefreshOut.ToolTip = L("Actualizar salidas y dongles HID", "Refresh outputs and HID dongles");
                _lblAddOutDev.Text = L("Dispositivo de salida", "Output device");
                _lblAddOutMode.Text = L("Modo de detecci\u00F3n", "Detection mode");
                _btnAddOutConfirm.Content = L("A\u00F1adir", "Add");
                _btnAddOutCancel.Content = L("Cancelar", "Cancel");

                // Microphones tab
                _chkAutoSwitchMicTitle.Text = Loc.T("mic.auto_toggle");
                _micExplainer.Text = Loc.T("mic.priority_desc");
                string addMicLabel = Loc.T("mic.add");
                _btnToggleAddMic.Content = addMicLabel.StartsWith("+") ? addMicLabel : ("+ " + addMicLabel);
                _btnRefreshMic.ToolTip = L("Actualizar micr\u00F3fonos y dongles HID", "Refresh microphones and HID dongles");
                _lblAddMicDev.Text = L("Micr\u00F3fono (entrada)", "Microphone (input)");
                _lblAddMicMode.Text = L("Modo de detecci\u00F3n", "Detection mode");
                _btnAddMicConfirm.Content = L("A\u00F1adir", "Add");
                _btnAddMicCancel.Content = L("Cancelar", "Cancel");

                // Rules tab
                _btnScopeOutputs.Content = Loc.T("tab.outputs");
                _btnScopeMics.Content = Loc.T("tab.mics");
                ApplyRulesScopeLabels();
                _btnToggleRuleBuilder.Content = L("+ Nueva regla", "+ New rule");
                _lblRuleType.Text = L("Regla", "Rule");
                _lblRuleRef.Text = L("Respecto a", "Relative to");
                _btnRuleConfirm.Content = L("A\u00F1adir regla", "Add rule");
                _btnRuleCancel.Content = L("Cancelar", "Cancel");
                ApplyTabButtonVisual(_btnScopeOutputs, !_rulesScopeIsMic);
                ApplyTabButtonVisual(_btnScopeMics, _rulesScopeIsMic);

                // Settings tab
                _chkStartupTitle.Text = L("Iniciar con Windows", "Start with Windows");
                _chkSwitchCommTitle.Text = L(
                    "Cambiar tambi\u00E9n comunicaciones (Discord / llamadas)",
                    "Also switch communications (Discord / calls)");
                _lblHotkey.Text = Loc.T("hotkey.label");
                _chkNotifyTitle.Text = Loc.T("notify.on_switch");
                _lblLanguage.Text = L("Idioma / Language", "Language / Idioma");

                _advTitle.Text = L("Avanzado", "Advanced");
                _chkAutoResetPinnedTitle.Text = L(
                    "Restablecer apps fijadas autom\u00E1ticamente al cambiar",
                    "Auto-reset pinned apps when switching");
                _chkAutoResetPinnedDesc.Text = L(
                    "Libera aplicaciones atadas a una salida concreta en el mezclador de Windows.",
                    "Releases apps pinned to a specific output in the Windows volume mixer.");
                _btnResetAppsNow.Content = L("Restablecer apps fijadas ahora", "Reset pinned apps now");
                _btnOpenConfigDir.Content = L("Abrir carpeta de config.ini", "Open config.ini folder");

                PopulateHotkeySelector(_currentConfig.HotkeyPreset);
                PopulateLanguageSelector(_currentConfig.Language);
                PopulateAllSelectors();
                ApplyAllTooltips();
                RenderOutputsList();
                RenderMicList();
                RenderRulesList();
                UpdateCollapsibles();
                UpdateLiveStatus(_lastOutEval, _lastDefaultOut, _lastMicEval, _lastDefaultMic, !(_chkMasterAuto.IsChecked == true));
                SetDefaultFooterHint();
            }
            finally
            {
                _suppressAutoSave = false;
            }
        }

        private void PopulateAllSelectors()
        {
            PopulateDeviceCombo(_cbAddOutDev, SafeGetRenderEndpoints(), _currentConfig.PriorityDevices);
            PopulateDeviceCombo(_cbAddMicDev, SafeGetCaptureEndpoints(), _currentConfig.MicPriorityDevices);
            PopulateModeCombo(_cbAddOutMode);
            PopulateModeCombo(_cbAddMicMode);
            PopulateRuleBuilderSelectors();
        }

        private void PopulateRuleBuilderSelectors()
        {
            bool prevSup = _suppressAutoSave;
            _suppressAutoSave = true;
            try
            {
                List<AudioDeviceInfo> eps = _rulesScopeIsMic ? SafeGetCaptureEndpoints() : SafeGetRenderEndpoints();
                List<PriorityDeviceRule> configured = GetActivePriorityList();
                PopulateDeviceCombo(_cbRuleTarget, eps, configured);
                PopulateDeviceCombo(_cbRuleRef, eps, configured);
                if (_cbRuleRef.Items.Count > 1 && _cbRuleRef.SelectedIndex == _cbRuleTarget.SelectedIndex)
                {
                    _cbRuleRef.SelectedIndex = 1;
                }

                int prevIdx = _cbRuleType.SelectedIndex;
                _cbRuleType.Items.Clear();
                _cbRuleType.Items.Add(new ConditionChoiceItem { Condition = ConditionType.DoNotOverride, DisplayText = L("No interrumpir si est\u00E1 activo", "Don't interrupt when active"), DotBrush = _amberBrush });
                _cbRuleType.Items.Add(new ConditionChoiceItem { Condition = ConditionType.OnlySwitchFrom, DisplayText = L("Solo cambiar desde", "Only switch from"), DotBrush = _blueCore });
                _cbRuleType.Items.Add(new ConditionChoiceItem { Condition = ConditionType.ForceOverride, DisplayText = L("Reemplazar siempre a", "Always take over from"), DotBrush = _greenBrush });
                _cbRuleType.SelectedIndex = (prevIdx >= 0 && prevIdx < _cbRuleType.Items.Count) ? prevIdx : 0;
            }
            finally
            {
                _suppressAutoSave = prevSup;
            }
        }

        private void PopulateDeviceCombo(ComboBox cb, List<AudioDeviceInfo> endpoints, List<PriorityDeviceRule> configured)
        {
            string prevId = GetSelectedDeviceId(cb);
            cb.Items.Clear();
            HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < endpoints.Count; i++)
            {
                AudioDeviceInfo dev = endpoints[i];
                cb.Items.Add(BuildDeviceChoiceItem(dev));
                known.Add(BuildDeviceKey(dev.Id, dev.FriendlyName));
            }
            if (configured != null)
            {
                for (int i = 0; i < configured.Count; i++)
                {
                    PriorityDeviceRule r = configured[i];
                    if (r == null) continue;
                    string k = BuildDeviceKey(r.DeviceId, r.NameFallback);
                    if (!known.Contains(k) && !string.IsNullOrEmpty(r.NameFallback))
                    {
                        cb.Items.Add(BuildOfflineChoiceItem(r.DeviceId, r.NameFallback));
                        known.Add(k);
                    }
                }
            }
            RestoreDeviceSelection(cb, prevId, 0);
        }

        private void PopulateModeCombo(ComboBox cb)
        {
            int prevIdx = cb.SelectedIndex;
            cb.Items.Clear();
            cb.Items.Add(CreateDetectionChoice(DetectionMode.Auto, "", L("Autom\u00E1tico", "Auto"), _greenBrush, "[Smart]", _greenBrush));
            cb.Items.Add(CreateDetectionChoice(DetectionMode.WindowsEndpoint, "", L("Windows (BT / Cable)", "Windows (BT / Wired)"), _blueCore, "[Universal]", _blueAccent));
            cb.Items.Add(CreateDetectionChoice(DetectionMode.AlwaysActive, "", L("Siempre activo", "Always active"), _amberBrush, "[Fallback]", _amberBrush));

            if (_hidDetector != null)
            {
                try
                {
                    List<HidDongleInfo> dongles = _hidDetector.ScanSupportedDongles();
                    if (dongles != null)
                    {
                        for (int i = 0; i < dongles.Count; i++)
                        {
                            HidDongleInfo d = dongles[i];
                            cb.Items.Add(CreateDetectionChoice(DetectionMode.HidDongle, d.ProfileId ?? "", "HID: " + (d.DisplayName ?? d.ProfileId), _tealBrush, "[2.4G]", _tealBrush));
                        }
                    }
                }
                catch { }
            }
            cb.SelectedIndex = (prevIdx >= 0 && prevIdx < cb.Items.Count) ? prevIdx : 0;
        }

        private void PopulateHotkeySelector(string preset)
        {
            bool prevSup = _suppressAutoSave;
            _suppressAutoSave = true;
            try
            {
                string val = string.IsNullOrEmpty(preset) ? "Ctrl+Alt+A" : preset.Trim();
                _cbHotkey.Items.Clear();
                _cbHotkey.Items.Add(new SimpleChoiceItem { Value = "None", DisplayText = Loc.T("hotkey.none"), DotBrush = _grayDot });
                _cbHotkey.Items.Add(new SimpleChoiceItem { Value = "Ctrl+Alt+A", DisplayText = Loc.T("hotkey.ctrl_alt_a"), DotBrush = _blueCore });
                _cbHotkey.Items.Add(new SimpleChoiceItem { Value = "Ctrl+Shift+A", DisplayText = Loc.T("hotkey.ctrl_shift_a"), DotBrush = _tealBrush });
                _cbHotkey.Items.Add(new SimpleChoiceItem { Value = "Ctrl+Alt+S", DisplayText = Loc.T("hotkey.ctrl_alt_s"), DotBrush = _amberBrush });

                int idx = 1;
                if (string.Equals(val, "None", StringComparison.OrdinalIgnoreCase)) idx = 0;
                else if (string.Equals(val, "Ctrl+Shift+A", StringComparison.OrdinalIgnoreCase)) idx = 2;
                else if (string.Equals(val, "Ctrl+Alt+S", StringComparison.OrdinalIgnoreCase)) idx = 3;
                _cbHotkey.SelectedIndex = idx;
            }
            finally
            {
                _suppressAutoSave = prevSup;
            }
        }

        private void PopulateLanguageSelector(string langCode)
        {
            bool prevSup = _suppressAutoSave;
            _suppressAutoSave = true;
            try
            {
                string code = string.IsNullOrEmpty(langCode) ? "auto" : langCode.Trim().ToLowerInvariant();
                if (code != "es" && code != "en") code = "auto";

                _cbLanguage.Items.Clear();
                _cbLanguage.Items.Add(new SimpleChoiceItem { Value = "auto", DisplayText = L("Autom\u00E1tico (Windows)", "Auto (Windows)"), DotBrush = _greenBrush });
                _cbLanguage.Items.Add(new SimpleChoiceItem { Value = "es", DisplayText = "Espa\u00F1ol", DotBrush = _amberBrush });
                _cbLanguage.Items.Add(new SimpleChoiceItem { Value = "en", DisplayText = "English", DotBrush = _blueCore });

                _cbLanguage.SelectedIndex = code == "es" ? 1 : (code == "en" ? 2 : 0);
            }
            finally
            {
                _suppressAutoSave = prevSup;
            }
        }

        private void RenderOutputsList()
        {
            RenderPriorityPanel(_outListPanel, _currentConfig.PriorityDevices, _lastOutEval, false);
        }

        private void RenderMicList()
        {
            RenderPriorityPanel(_micListPanel, _currentConfig.MicPriorityDevices, _lastMicEval, true);
        }

        private void RenderPriorityPanel(StackPanel targetPanel, List<PriorityDeviceRule> rules, EvaluationResult eval, bool isMic)
        {
            if (_rowMenuOpen)
            {
                _pendingRowRefresh = true;
                return;
            }

            targetPanel.Children.Clear();
            if (rules == null) return;

            if (rules.Count == 0)
            {
                Border empty = new Border { Background = _bgRow, BorderBrush = _borderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 24, 18, 24) };
                TextBlock txt = new TextBlock
                {
                    Text = isMic
                        ? Loc.T("mic.none_configured")
                        : L("Todav\u00EDa no hay salidas.\nUsa el panel inferior para a\u00F1adir tus auriculares y altavoces.",
                            "No outputs yet.\nUse the panel below to add your headset and speakers."),
                    FontSize = 12,
                    Foreground = _textMuted,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                empty.Child = txt;
                targetPanel.Children.Add(empty);
                return;
            }

            for (int i = 0; i < rules.Count; i++)
            {
                int idx = i;
                PriorityDeviceRule rule = rules[i];
                DeviceLiveState live = FindLiveState(eval, rule, i);
                bool isWinner = IsRuleWinner(eval, rule);
                bool isFallback = (rule.DetectionMode == DetectionMode.AlwaysActive);
                bool isLocked = IsRuleLocked(rule, isMic);
                bool lockedOff = isLocked && (live == null || live.Status == null || live.Status.State != HeadsetConnectionState.Connected);

                Border row = new Border
                {
                    Background = isWinner ? _bgRowWinner : _bgRow,
                    BorderBrush = isWinner
                        ? ((lockedOff || isFallback) ? CreateBrush(46, 82, 138) : CreateBrush(44, 92, 68))
                        : _borderCard,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Margin = new Thickness(0, 0, 0, 8),
                    ClipToBounds = true
                };
                if (!rule.Enabled && !isLocked) row.Opacity = 0.55;

                Grid outer = new Grid();
                outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border accent = new Border
                {
                    Background = isWinner
                        ? ((lockedOff || isFallback) ? _blueCore : _greenBrush)
                        : Brushes.Transparent
                };
                Grid.SetColumn(accent, 0);
                outer.Children.Add(accent);

                Grid inner = new Grid { Margin = new Thickness(12, 11, 10, 11) };
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock rankNum = new TextBlock
                {
                    Text = (i + 1).ToString(),
                    FontSize = 16,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = isWinner
                        ? ((lockedOff || isFallback) ? _blueAccent : _greenBrush)
                        : _textMuted,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(rankNum, 0);
                inner.Children.Add(rankNum);

                Brush dotBrush = _grayDot;
                if (isLocked)
                {
                    dotBrush = lockedOff ? _grayDot : _greenBrush;
                }
                else if (rule.Enabled)
                {
                    if (live != null && live.BlockedByCondition) dotBrush = _amberBrush;
                    else if (isWinner) dotBrush = isFallback ? _blueCore : _greenBrush;
                    else if (live != null && live.Status != null && live.Status.State == HeadsetConnectionState.Connected) dotBrush = _greenBrush;
                }
                Ellipse dot = new Ellipse { Width = 8.5, Height = 8.5, Fill = dotBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 11, 0) };
                Grid.SetColumn(dot, 1);
                inner.Children.Add(dot);

                StackPanel textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                string displayName = !string.IsNullOrEmpty(rule.NameFallback) ? rule.NameFallback : rule.DeviceId;
                TextBlock nameTxt = new TextBlock { Text = displayName, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = _textPrimary, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = displayName };
                Brush subColor;
                string subText = BuildHumanStatusLine(rule, i, live, isWinner, isMic, out subColor);
                TextBlock subTxt = new TextBlock { Text = subText, FontSize = 11.1, Foreground = subColor, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0), ToolTip = subText };
                textStack.Children.Add(nameTxt);
                textStack.Children.Add(subTxt);
                Grid.SetColumn(textStack, 2);
                inner.Children.Add(textStack);

                StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                Button btnLock = new Button
                {
                    Style = _iconButtonStyle,
                    Content = CreatePadlockIcon(isLocked, isLocked ? _blueAccent : _textMuted),
                    Background = isLocked ? CreateBrush(23, 37, 66) : Brushes.Transparent,
                    BorderBrush = isLocked ? _blueBorder : Brushes.Transparent,
                    Margin = new Thickness(0, 0, 2, 0)
                };
                SetTip(btnLock, isLocked ? Loc.T("lock.unpin_tooltip") : Loc.T("lock.pin_tooltip"));
                btnLock.Click += delegate { ToggleLockDevice(rule, isMic); };

                Button btnUp = new Button { Content = "\u25B2", Style = _iconButtonStyle, IsEnabled = (idx > 0) };
                SetTip(btnUp, L("Subir prioridad: se usar\u00E1 antes que los dispositivos de abajo.", "Move up: takes priority over devices below."));
                btnUp.Click += delegate { MovePriorityItem(isMic, idx, -1); };

                Button btnDown = new Button { Content = "\u25BC", Style = _iconButtonStyle, IsEnabled = (idx < rules.Count - 1), Margin = new Thickness(2, 0, 2, 0) };
                SetTip(btnDown, L("Bajar prioridad: solo se usar\u00E1 si los de arriba est\u00E1n apagados.", "Move down: used only when devices above are off."));
                btnDown.Click += delegate { MovePriorityItem(isMic, idx, 1); };

                Button btnMore = new Button { Content = "\u22EF", Style = _iconButtonStyle, FontSize = 15, FontWeight = FontWeights.Bold };
                SetTip(btnMore, L("M\u00E1s opciones: probar ahora, modo de detecci\u00F3n, pausar o quitar.", "More options: test now, detection mode, pause, or remove."));
                btnMore.Click += delegate
                {
                    ContextMenu cm = BuildRowContextMenu(rule, idx, isMic);
                    cm.PlacementTarget = btnMore;
                    cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                    cm.Opened += delegate { _rowMenuOpen = true; };
                    cm.Closed += delegate
                    {
                        _rowMenuOpen = false;
                        if (_pendingRowRefresh)
                        {
                            _pendingRowRefresh = false;
                            RenderOutputsList();
                            RenderMicList();
                        }
                    };
                    cm.IsOpen = true;
                };
                btns.Children.Add(btnLock);
                btns.Children.Add(btnUp);
                btns.Children.Add(btnDown);
                btns.Children.Add(btnMore);
                Grid.SetColumn(btns, 3);
                inner.Children.Add(btns);

                Grid.SetColumn(inner, 1);
                outer.Children.Add(inner);
                row.Child = outer;
                targetPanel.Children.Add(row);
            }
        }

        private string BuildHumanStatusLine(PriorityDeviceRule rule, int index, DeviceLiveState live, bool isWinner, bool isMic, out Brush fg)
        {
            if (IsRuleLocked(rule, isMic))
            {
                string lockBat = (live != null && live.Status != null && live.Status.BatteryPercent.HasValue)
                    ? string.Format(L(" \u00B7 Bater\u00EDa {0}%", " \u00B7 Battery {0}%"), live.Status.BatteryPercent.Value)
                    : "";
                if (live != null && live.Status != null && live.Status.State == HeadsetConnectionState.Connected)
                {
                    fg = _greenBrush;
                    return L("Fijado siempre \u00B7 En uso", "Locked \u00B7 Active") + lockBat;
                }
                fg = _blueAccent;
                return L("Fijado siempre \u00B7 Apagado", "Locked \u00B7 Off");
            }
            if (!rule.Enabled)
            {
                fg = _textMuted;
                return L("Desactivado", "Disabled");
            }
            string roleLabel = (rule.DetectionMode == DetectionMode.AlwaysActive) ? L("Respaldo", "Fallback") : FormatOrdinal(index + 1);

            if (live != null && live.BlockedByCondition)
            {
                fg = _amberBrush;
                return L("Bloqueado \u00B7 ", "Blocked \u00B7 ") + (!string.IsNullOrEmpty(live.BlockReason) ? live.BlockReason : L("por regla", "by rule"));
            }

            string bat = (live != null && live.Status != null && live.Status.BatteryPercent.HasValue)
                ? string.Format(L(" \u00B7 Bater\u00EDa {0}%", " \u00B7 Battery {0}%"), live.Status.BatteryPercent.Value)
                : "";

            if (isWinner)
            {
                fg = (rule.DetectionMode == DetectionMode.AlwaysActive) ? _blueAccent : _greenBrush;
                return roleLabel + L(" \u00B7 En uso", " \u00B7 In use") + bat;
            }
            if (rule.DetectionMode == DetectionMode.AlwaysActive)
            {
                fg = _textSecondary;
                return L("Respaldo \u00B7 Siempre disponible", "Fallback \u00B7 Always available");
            }
            if (live != null && live.Status != null)
            {
                if (live.Status.State == HeadsetConnectionState.Connected)
                {
                    fg = _textSecondary;
                    return roleLabel + L(" \u00B7 Encendido", " \u00B7 Powered on") + bat;
                }
                if (live.Status.State == HeadsetConnectionState.Disconnected)
                {
                    fg = _textMuted;
                    return roleLabel + L(" \u00B7 Apagado", " \u00B7 Off");
                }
            }
            fg = _textMuted;
            return roleLabel + L(" \u00B7 Sin se\u00F1al", " \u00B7 No signal");
        }

        private static string FormatOrdinal(int rank)
        {
            if (!Loc.IsEnglish) return rank + ".\u00BA";
            if (rank == 1) return "1st";
            if (rank == 2) return "2nd";
            if (rank == 3) return "3rd";
            return rank + "th";
        }

        private ContextMenu BuildRowContextMenu(PriorityDeviceRule rule, int index, bool isMic)
        {
            ContextMenu cm = new ContextMenu { Style = _darkMenuStyle };

            MenuItem miUse = new MenuItem { Style = _darkMenuItemStyle, Header = L("Usar ahora (probar)", "Use now (test)") };
            miUse.Click += delegate
            {
                if (isMic && _onManualSwitchMic != null)
                    _onManualSwitchMic(rule.DeviceId, rule.NameFallback, _currentConfig.SwitchCommunications);
                else if (!isMic && _onManualSwitchOutput != null)
                    _onManualSwitchOutput(rule.DeviceId, rule.NameFallback, _currentConfig.SwitchCommunications);
            };
            cm.Items.Add(miUse);

            bool isLocked = IsRuleLocked(rule, isMic);
            MenuItem miLock = new MenuItem
            {
                Style = _darkMenuItemStyle,
                Header = isLocked ? Loc.T("lock.unpin_menu") : Loc.T("lock.pin_menu"),
                IsChecked = isLocked
            };
            miLock.Click += delegate { ToggleLockDevice(rule, isMic); };
            cm.Items.Add(miLock);

            MenuItem miMode = new MenuItem { Style = _darkMenuItemStyle, Header = L("Modo de detecci\u00F3n", "Detection mode") };
            miMode.Items.Add(BuildModeMenuItem(rule, DetectionMode.Auto, "", L("Autom\u00E1tico", "Auto"), isMic));
            miMode.Items.Add(BuildModeMenuItem(rule, DetectionMode.WindowsEndpoint, "", L("Windows (BT / Cable)", "Windows (BT / Wired)"), isMic));
            miMode.Items.Add(BuildModeMenuItem(rule, DetectionMode.AlwaysActive, "", L("Siempre activo (respaldo)", "Always active (fallback)"), isMic));

            if (_hidDetector != null)
            {
                try
                {
                    List<HidDongleInfo> dongles = _hidDetector.ScanSupportedDongles();
                    if (dongles != null && dongles.Count > 0)
                    {
                        miMode.Items.Add(new Separator { Style = _darkMenuSepStyle });
                        for (int i = 0; i < dongles.Count; i++)
                        {
                            HidDongleInfo d = dongles[i];
                            miMode.Items.Add(BuildModeMenuItem(rule, DetectionMode.HidDongle, d.ProfileId ?? "", "HID: " + (d.DisplayName ?? d.ProfileId), isMic));
                        }
                    }
                }
                catch { }
            }
            cm.Items.Add(miMode);
            cm.Items.Add(new Separator { Style = _darkMenuSepStyle });

            MenuItem miToggle = new MenuItem { Style = _darkMenuItemStyle, Header = rule.Enabled ? L("Desactivar", "Disable") : L("Activar", "Enable") };
            miToggle.Click += delegate
            {
                rule.Enabled = !rule.Enabled;
                if (isMic) RenderMicList(); else RenderOutputsList();
                TriggerAutoSave();
            };
            cm.Items.Add(miToggle);

            MenuItem miRemove = new MenuItem { Style = _darkMenuItemStyle, Header = L("Quitar", "Remove"), Foreground = CreateBrush(248, 113, 113) };
            miRemove.Click += delegate { RemovePriorityItem(isMic, index); };
            cm.Items.Add(miRemove);

            return cm;
        }

        private MenuItem BuildModeMenuItem(PriorityDeviceRule rule, DetectionMode mode, string profileId, string label, bool isMic)
        {
            MenuItem mi = new MenuItem { Style = _darkMenuItemStyle, Header = label, IsCheckable = false };
            mi.IsChecked = (rule.DetectionMode == mode) &&
                (mode != DetectionMode.HidDongle || string.Equals(rule.HidProfileId ?? "", profileId ?? "", StringComparison.OrdinalIgnoreCase));
            mi.Click += delegate
            {
                rule.DetectionMode = mode;
                rule.HidProfileId = (mode == DetectionMode.HidDongle) ? (profileId ?? "") : "";
                if (isMic) RenderMicList(); else RenderOutputsList();
                TriggerAutoSave();
            };
            return mi;
        }

        private void RenderRulesList()
        {
            _rulesListPanel.Children.Clear();
            List<ConditionalRule> rules = GetActiveRulesList();
            if (rules == null) return;

            if (rules.Count == 0)
            {
                Border empty = new Border { Background = _bgRow, BorderBrush = _borderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 22, 16, 22) };
                empty.Child = new TextBlock
                {
                    Text = _rulesScopeIsMic
                        ? L("Sin excepciones: siempre se usar\u00E1 el primer micr\u00F3fono encendido.",
                            "No exceptions: the first powered-on microphone always wins.")
                        : L("Sin excepciones: siempre sonar\u00E1 la primera salida encendida.",
                            "No exceptions: the first powered-on output always wins."),
                    FontSize = 11.8,
                    Foreground = _textMuted,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                _rulesListPanel.Children.Add(empty);
                return;
            }

            for (int i = 0; i < rules.Count; i++)
            {
                int idx = i;
                ConditionalRule cr = rules[i];
                Border row = new Border { Background = _bgRow, BorderBrush = _borderCard, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11, 10, 11), Margin = new Thickness(0, 0, 0, 8) };
                if (!cr.Enabled) row.Opacity = 0.55;

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Ellipse dot = new Ellipse
                {
                    Width = 7.5,
                    Height = 7.5,
                    Fill = cr.Condition == ConditionType.DoNotOverride ? _amberBrush : (cr.Condition == ConditionType.OnlySwitchFrom ? _blueCore : _greenBrush),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 11, 0)
                };
                Grid.SetColumn(dot, 0);
                g.Children.Add(dot);

                TextBlock sentence = BuildNaturalRuleSentence(cr, _rulesScopeIsMic);
                sentence.VerticalAlignment = VerticalAlignment.Center;
                sentence.Margin = new Thickness(0, 0, 12, 0);
                Grid.SetColumn(sentence, 1);
                g.Children.Add(sentence);

                StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                CheckBox toggle = new CheckBox { Style = _compactToggleStyle, IsChecked = cr.Enabled, Margin = new Thickness(0, 0, 8, 0) };
                SetTip(toggle, L("Activa o pausa temporalmente esta regla.", "Temporarily enable or pause this rule."));
                toggle.Click += delegate { cr.Enabled = (toggle.IsChecked == true); RenderRulesList(); TriggerAutoSave(); };
                Button btnDel = new Button { Content = "\u2715", Style = _dangerIconButtonStyle };
                SetTip(btnDel, L("Elimina esta regla de forma permanente.", "Permanently delete this rule."));
                btnDel.Click += delegate { RemoveRule(idx); };
                right.Children.Add(toggle);
                right.Children.Add(btnDel);
                Grid.SetColumn(right, 2);
                g.Children.Add(right);

                row.Child = g;
                _rulesListPanel.Children.Add(row);
            }
        }

        private TextBlock BuildNaturalRuleSentence(ConditionalRule cr, bool isMic)
        {
            TextBlock tb = new TextBlock { FontSize = 12.1, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            string target = ShortenHuman(!string.IsNullOrEmpty(cr.TargetNameFallback) ? cr.TargetNameFallback : cr.TargetDeviceId);
            string refName = ShortenHuman(!string.IsNullOrEmpty(cr.ReferenceNameFallback) ? cr.ReferenceNameFallback : cr.ReferenceDeviceId);
            Brush muted = CreateBrush(203, 213, 225);

            if (cr.Condition == ConditionType.DoNotOverride)
            {
                if (Loc.IsEnglish)
                {
                    tb.Inlines.Add(new Run("If ") { Foreground = muted });
                    tb.Inlines.Add(new Run(refName) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                    tb.Inlines.Add(new Run(isMic ? " is active, don\u2019t switch to " : " are playing, don\u2019t switch to ") { Foreground = muted });
                    tb.Inlines.Add(new Run(target) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                }
                else
                {
                    tb.Inlines.Add(new Run(isMic ? "Si est\u00E1 activo " : "Si ya suenan ") { Foreground = muted });
                    tb.Inlines.Add(new Run(refName) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                    tb.Inlines.Add(new Run(", no cambiar a ") { Foreground = muted });
                    tb.Inlines.Add(new Run(target) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                }
            }
            else if (cr.Condition == ConditionType.OnlySwitchFrom)
            {
                if (Loc.IsEnglish)
                {
                    tb.Inlines.Add(new Run("Switch to ") { Foreground = muted });
                    tb.Inlines.Add(new Run(target) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                    tb.Inlines.Add(new Run(" only when ") { Foreground = muted });
                    tb.Inlines.Add(new Run(refName) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                    tb.Inlines.Add(new Run(isMic ? " is active" : " are active") { Foreground = muted });
                }
                else
                {
                    tb.Inlines.Add(new Run("Cambiar a ") { Foreground = muted });
                    tb.Inlines.Add(new Run(target) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                    tb.Inlines.Add(new Run(isMic ? " solo si estaba activo " : " solo si estaban sonando ") { Foreground = muted });
                    tb.Inlines.Add(new Run(refName) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                }
            }
            else
            {
                tb.Inlines.Add(new Run(target) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
                tb.Inlines.Add(new Run(Loc.IsEnglish ? " always takes over from " : " siempre reemplaza a ") { Foreground = muted });
                tb.Inlines.Add(new Run(refName) { Foreground = _textPrimary, FontWeight = FontWeights.SemiBold });
            }

            tb.ToolTip = (cr.TargetNameFallback ?? "") + " / " + (cr.ReferenceNameFallback ?? "");
            return tb;
        }

        private List<PriorityDeviceRule> GetActivePriorityList()
        {
            if (_rulesScopeIsMic)
            {
                if (_currentConfig.MicPriorityDevices == null) _currentConfig.MicPriorityDevices = new List<PriorityDeviceRule>();
                return _currentConfig.MicPriorityDevices;
            }
            if (_currentConfig.PriorityDevices == null) _currentConfig.PriorityDevices = new List<PriorityDeviceRule>();
            return _currentConfig.PriorityDevices;
        }

        private List<ConditionalRule> GetActiveRulesList()
        {
            if (_rulesScopeIsMic)
            {
                if (_currentConfig.MicConditionalRules == null) _currentConfig.MicConditionalRules = new List<ConditionalRule>();
                return _currentConfig.MicConditionalRules;
            }
            if (_currentConfig.ConditionalRules == null) _currentConfig.ConditionalRules = new List<ConditionalRule>();
            return _currentConfig.ConditionalRules;
        }

        private void BtnTemplatePrimary_Click(object sender, RoutedEventArgs e)
        {
            List<PriorityDeviceRule> list = GetActivePriorityList();
            if (list.Count < 2) return;
            PriorityDeviceRule target = list[0];
            PriorityDeviceRule fallback = list[list.Count - 1];
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].DetectionMode == DetectionMode.AlwaysActive) { fallback = list[i]; break; }
            }
            AddRuleIfNew(target, ConditionType.DoNotOverride, fallback);
        }

        private void BtnTemplateSecondary_Click(object sender, RoutedEventArgs e)
        {
            List<PriorityDeviceRule> list = GetActivePriorityList();
            if (list.Count < 2) return;
            AddRuleIfNew(list[0], ConditionType.OnlySwitchFrom, list[1]);
        }

        private void AddRuleIfNew(PriorityDeviceRule target, ConditionType cond, PriorityDeviceRule reference)
        {
            if (target == null || reference == null ||
                string.Equals(BuildDeviceKey(target.DeviceId, target.NameFallback), BuildDeviceKey(reference.DeviceId, reference.NameFallback), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            List<ConditionalRule> rules = GetActiveRulesList();
            for (int i = 0; i < rules.Count; i++)
            {
                ConditionalRule existing = rules[i];
                if (existing != null && existing.Condition == cond &&
                    string.Equals(BuildDeviceKey(existing.TargetDeviceId, existing.TargetNameFallback), BuildDeviceKey(target.DeviceId, target.NameFallback), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(BuildDeviceKey(existing.ReferenceDeviceId, existing.ReferenceNameFallback), BuildDeviceKey(reference.DeviceId, reference.NameFallback), StringComparison.OrdinalIgnoreCase))
                {
                    SetFooterMessage(L("Esa regla ya existe.", "That rule already exists."), true);
                    return;
                }
            }
            rules.Add(new ConditionalRule
            {
                TargetDeviceId = target.DeviceId ?? "",
                TargetNameFallback = target.NameFallback ?? "",
                Condition = cond,
                ReferenceDeviceId = reference.DeviceId ?? "",
                ReferenceNameFallback = reference.NameFallback ?? "",
                Enabled = true
            });
            RenderRulesList();
            TriggerAutoSave();
        }

        private void MovePriorityItem(bool isMic, int index, int delta)
        {
            List<PriorityDeviceRule> list = isMic ? _currentConfig.MicPriorityDevices : _currentConfig.PriorityDevices;
            int target = index + delta;
            if (list == null || index < 0 || index >= list.Count || target < 0 || target >= list.Count) return;
            PriorityDeviceRule item = list[index];
            list.RemoveAt(index);
            list.Insert(target, item);
            if (isMic) RenderMicList(); else RenderOutputsList();
            TriggerAutoSave();
        }

        private void RemovePriorityItem(bool isMic, int index)
        {
            List<PriorityDeviceRule> list = isMic ? _currentConfig.MicPriorityDevices : _currentConfig.PriorityDevices;
            if (list == null || index < 0 || index >= list.Count) return;
            list.RemoveAt(index);
            if (list.Count == 0)
            {
                if (isMic) _addMicPanelExpanded = true; else _addOutPanelExpanded = true;
            }
            PopulateAllSelectors();
            if (isMic) RenderMicList(); else RenderOutputsList();
            UpdateCollapsibles();
            TriggerAutoSave();
        }

        private void RemoveRule(int index)
        {
            List<ConditionalRule> rules = GetActiveRulesList();
            if (index < 0 || index >= rules.Count) return;
            rules.RemoveAt(index);
            if (rules.Count == 0) _ruleBuilderExpanded = true;
            RenderRulesList();
            UpdateCollapsibles();
            TriggerAutoSave();
        }

        private void AddPriorityDevice(bool isMic)
        {
            ComboBox cbDev = isMic ? _cbAddMicDev : _cbAddOutDev;
            ComboBox cbMode = isMic ? _cbAddMicMode : _cbAddOutMode;
            DeviceChoiceItem dev = cbDev.SelectedItem as DeviceChoiceItem;
            DetectionChoiceItem mode = cbMode.SelectedItem as DetectionChoiceItem;
            if (dev == null)
            {
                SetFooterMessage(L("Selecciona un dispositivo.", "Select a device."), true);
                return;
            }

            List<PriorityDeviceRule> list = isMic ? _currentConfig.MicPriorityDevices : _currentConfig.PriorityDevices;
            if (list == null)
            {
                list = new List<PriorityDeviceRule>();
                if (isMic) _currentConfig.MicPriorityDevices = list; else _currentConfig.PriorityDevices = list;
            }

            string key = BuildDeviceKey(dev.Id, dev.FriendlyName);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && string.Equals(BuildDeviceKey(list[i].DeviceId, list[i].NameFallback), key, StringComparison.OrdinalIgnoreCase))
                {
                    SetFooterMessage(L("Ese dispositivo ya est\u00E1 en la lista.", "That device is already in the list."), true);
                    return;
                }
            }

            list.Add(new PriorityDeviceRule
            {
                DeviceId = dev.Id ?? "",
                NameFallback = dev.FriendlyName ?? "",
                DetectionMode = mode != null ? mode.Mode : DetectionMode.Auto,
                HidProfileId = (mode != null && mode.Mode == DetectionMode.HidDongle) ? (mode.ProfileId ?? "") : "",
                Enabled = true
            });
            if (isMic) _addMicPanelExpanded = false; else _addOutPanelExpanded = false;
            PopulateAllSelectors();
            if (isMic) RenderMicList(); else RenderOutputsList();
            UpdateCollapsibles();
            TriggerAutoSave();
        }

        private void BtnAddRule_Click(object sender, RoutedEventArgs e)
        {
            DeviceChoiceItem target = _cbRuleTarget.SelectedItem as DeviceChoiceItem;
            ConditionChoiceItem cond = _cbRuleType.SelectedItem as ConditionChoiceItem;
            DeviceChoiceItem reference = _cbRuleRef.SelectedItem as DeviceChoiceItem;
            if (target == null || cond == null || reference == null) return;
            if (string.Equals(BuildDeviceKey(target.Id, target.FriendlyName), BuildDeviceKey(reference.Id, reference.FriendlyName), StringComparison.OrdinalIgnoreCase))
            {
                SetFooterMessage(L("Elige dos dispositivos distintos.", "Pick two different devices."), true);
                return;
            }
            GetActiveRulesList().Add(new ConditionalRule
            {
                TargetDeviceId = target.Id ?? "",
                TargetNameFallback = target.FriendlyName ?? "",
                Condition = cond.Condition,
                ReferenceDeviceId = reference.Id ?? "",
                ReferenceNameFallback = reference.FriendlyName ?? "",
                Enabled = true
            });
            _ruleBuilderExpanded = false;
            RenderRulesList();
            UpdateCollapsibles();
            TriggerAutoSave();
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            PopulateAllSelectors();
            RenderOutputsList();
            RenderMicList();
            SetFooterMessage(L("Dispositivos actualizados.", "Devices refreshed."), false);
        }

        private void CbHotkey_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoSave) return;
            SimpleChoiceItem item = _cbHotkey.SelectedItem as SimpleChoiceItem;
            if (item == null) return;
            _currentConfig.HotkeyPreset = item.Value ?? "None";
            TriggerAutoSave();
        }

        private void CbLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoSave) return;
            SimpleChoiceItem item = _cbLanguage.SelectedItem as SimpleChoiceItem;
            if (item == null) return;
            string code = item.Value ?? "auto";
            _currentConfig.Language = code;
            Loc.SetLanguage(code);
            ApplyLanguageToUi();
            if (_onLanguageChanged != null) _onLanguageChanged(code);
            FlashSaved();
        }

        private void TriggerAutoSave()
        {
            if (_suppressAutoSave) return;
            _currentConfig.HasCompletedSetup = true;
            if (_currentConfig.PollIntervalMs < 500) _currentConfig.PollIntervalMs = 1500;
            bool startup = (_chkStartup.IsChecked == true);
            if (_onConfigChanged != null) _onConfigChanged(CloneConfig(_currentConfig), startup);
            FlashSaved();
        }

        public void FlashSaved()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(FlashSaved)); return; }
            _footerStatusText.Text = L("\u2713 Guardado", "\u2713 Saved");
            _footerStatusText.Foreground = _greenBrush;
            _savedFlashTimer.Stop();
            _savedFlashTimer.Start();
        }

        private void SetDefaultFooterHint()
        {
            _footerStatusText.Text = L("Al cerrar (\u00D7) sigue en la bandeja", "Closing (\u00D7) minimizes to tray");
            _footerStatusText.Foreground = _textMuted;
        }

        public void SelectTab(string tabName)
        {
            if (!Dispatcher.CheckAccess())
            {
                string captured = tabName;
                Dispatcher.BeginInvoke(new Action(delegate { SelectTab(captured); }));
                return;
            }
            string n = (tabName ?? "outputs").Trim().ToLowerInvariant();
            if (n == "priority" || n == "outputs") n = "outputs";
            else if (n == "mics" || n == "microphones") n = "mics";
            else if (n == "conditions" || n == "rules") n = "rules";
            else if (n != "settings") n = "outputs";

            _panelOutputs.Visibility = n == "outputs" ? Visibility.Visible : Visibility.Collapsed;
            _panelMics.Visibility = n == "mics" ? Visibility.Visible : Visibility.Collapsed;
            _panelRules.Visibility = n == "rules" ? Visibility.Visible : Visibility.Collapsed;
            _panelSettings.Visibility = n == "settings" ? Visibility.Visible : Visibility.Collapsed;

            ApplyTabButtonVisual(_tabBtnOutputs, n == "outputs");
            ApplyTabButtonVisual(_tabBtnMics, n == "mics");
            ApplyTabButtonVisual(_tabBtnRules, n == "rules");
            ApplyTabButtonVisual(_tabBtnSettings, n == "settings");
        }

        private void ApplyTabButtonVisual(Button btn, bool active)
        {
            btn.Background = active ? _bgTabActive : Brushes.Transparent;
            btn.BorderBrush = active ? _blueBorder : Brushes.Transparent;
            btn.Foreground = active ? _textPrimary : _textSecondary;
        }

        private void SyncControlsFromConfig(AppConfig cfg, bool startupEnabled)
        {
            _chkMasterAuto.IsChecked = cfg.AutoSwitchEnabled;
            _chkAutoSwitchMic.IsChecked = cfg.AutoSwitchMic;
            _chkStartup.IsChecked = startupEnabled;
            _chkSwitchComm.IsChecked = cfg.SwitchCommunications;
            _chkNotify.IsChecked = cfg.ShowSwitchNotifications;
            _chkAutoResetPinned.IsChecked = cfg.AutoResetPinnedApps;
        }

        public void ReloadFromConfig(AppConfig cfg)
        {
            if (cfg == null) return;
            _suppressAutoSave = true;
            try
            {
                _currentConfig = CloneConfig(cfg);
                SyncControlsFromConfig(_currentConfig, SafeIsStartupEnabled());
                PopulateHotkeySelector(_currentConfig.HotkeyPreset);
                PopulateLanguageSelector(_currentConfig.Language);
                PopulateAllSelectors();
                ApplyAllTooltips();
                RenderOutputsList();
                RenderMicList();
                RenderRulesList();
                UpdateCollapsibles();
            }
            finally
            {
                _suppressAutoSave = false;
            }
        }

        public void UpdateLiveStatus(EvaluationResult eval, AudioDeviceInfo defaultOut, bool paused)
        {
            UpdateLiveStatus(eval, defaultOut, _lastMicEval, _lastDefaultMic, paused);
        }

        public void UpdateLiveStatus(EvaluationResult outEval, AudioDeviceInfo defaultOut, EvaluationResult micEval, AudioDeviceInfo defaultMic, bool paused)
        {
            if (!Dispatcher.CheckAccess())
            {
                EvaluationResult co = outEval, cm = micEval;
                AudioDeviceInfo doOut = defaultOut, doMic = defaultMic;
                bool cp = paused;
                Dispatcher.BeginInvoke(new Action(delegate { UpdateLiveStatus(co, doOut, cm, doMic, cp); }));
                return;
            }

            _lastOutEval = outEval;
            _lastMicEval = micEval;
            _lastDefaultOut = defaultOut;
            _lastDefaultMic = defaultMic;

            bool prevSup = _suppressAutoSave;
            _suppressAutoSave = true;
            _chkMasterAuto.IsChecked = !paused;
            _suppressAutoSave = prevSup;

            PriorityDeviceRule winner = outEval != null ? outEval.Winner : null;
            DetectionStatus wStatus = outEval != null ? outEval.WinnerStatus : null;
            string activeOutName = (defaultOut != null && !string.IsNullOrEmpty(defaultOut.FriendlyName))
                ? ShortenHuman(defaultOut.FriendlyName)
                : (winner != null ? ShortenHuman(winner.NameFallback) : L("Sin salida", "No output"));

            if (paused)
            {
                _headerStatusDot.Fill = _amberBrush;
                _headerStatusText.Text = L("Pausado \u00B7 ", "Paused \u00B7 ") + activeOutName;
            }
            else if (winner != null && winner.DetectionMode == DetectionMode.AlwaysActive)
            {
                _headerStatusDot.Fill = _blueCore;
                _headerStatusText.Text = activeOutName;
            }
            else
            {
                _headerStatusDot.Fill = _greenBrush;
                string bat = (wStatus != null && wStatus.BatteryPercent.HasValue) ? string.Format(" \u00B7 {0}%", wStatus.BatteryPercent.Value) : "";
                _headerStatusText.Text = activeOutName + bat;
            }

            bool showMicHeader = _currentConfig.AutoSwitchMic &&
                (_currentConfig.MicPriorityDevices != null && _currentConfig.MicPriorityDevices.Count > 0);
            if (showMicHeader)
            {
                PriorityDeviceRule mWinner = micEval != null ? micEval.Winner : null;
                DetectionStatus mStatus = micEval != null ? micEval.WinnerStatus : null;
                string micName = (defaultMic != null && !string.IsNullOrEmpty(defaultMic.FriendlyName))
                    ? ShortenHuman(defaultMic.FriendlyName)
                    : (mWinner != null ? ShortenHuman(mWinner.NameFallback) : L("Sin micro", "No mic"));
                bool micOff = (mStatus != null && mStatus.State == HeadsetConnectionState.Disconnected);
                _headerMicDot.Fill = paused
                    ? _amberBrush
                    : (micOff ? _grayDot : (mWinner != null && mWinner.DetectionMode == DetectionMode.AlwaysActive ? _blueCore : _tealBrush));
                _headerMicText.Text = "Mic: " + micName + (micOff ? L(" (apagado)", " (off)") : "");
                _headerMicStatusGroup.Visibility = Visibility.Visible;
            }
            else
            {
                _headerMicStatusGroup.Visibility = Visibility.Collapsed;
            }

            RenderOutputsList();
            RenderMicList();
        }

        public void SetFooterMessage(string message, bool isError)
        {
            if (!Dispatcher.CheckAccess())
            {
                string cm = message; bool ce = isError;
                Dispatcher.BeginInvoke(new Action(delegate { SetFooterMessage(cm, ce); }));
                return;
            }
            _savedFlashTimer.Stop();
            _footerStatusText.Text = message ?? "";
            _footerStatusText.ToolTip = message;
            _footerStatusText.Foreground = isError ? _amberBrush : _textSecondary;
            _savedFlashTimer.Start();
        }

        public void ForceClose() { _forceClose = true; Close(); }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_forceClose) { e.Cancel = true; Hide(); }
        }

        private void OpenConfigFolder()
        {
            try
            {
                string path = ConfigStore.GetConfigPath();
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch { }
        }

        private static DeviceLiveState FindLiveState(EvaluationResult eval, PriorityDeviceRule rule, int index)
        {
            if (eval == null || eval.Devices == null || rule == null) return null;
            string key = BuildDeviceKey(rule.DeviceId, rule.NameFallback);
            for (int i = 0; i < eval.Devices.Count; i++)
            {
                DeviceLiveState ds = eval.Devices[i];
                if (ds != null && ds.Rule != null && string.Equals(BuildDeviceKey(ds.Rule.DeviceId, ds.Rule.NameFallback), key, StringComparison.OrdinalIgnoreCase))
                    return ds;
            }
            return (index >= 0 && index < eval.Devices.Count) ? eval.Devices[index] : null;
        }

        private static bool IsRuleWinner(EvaluationResult eval, PriorityDeviceRule rule)
        {
            if (eval == null || eval.Winner == null || rule == null) return false;
            return string.Equals(BuildDeviceKey(eval.Winner.DeviceId, eval.Winner.NameFallback), BuildDeviceKey(rule.DeviceId, rule.NameFallback), StringComparison.OrdinalIgnoreCase);
        }

        private static string GetSelectedDeviceId(ComboBox cb)
        {
            DeviceChoiceItem item = cb.SelectedItem as DeviceChoiceItem;
            return item != null ? (item.Id ?? "") : "";
        }

        private static void RestoreDeviceSelection(ComboBox cb, string previousId, int defaultIdx)
        {
            if (cb.Items.Count == 0) return;
            if (!string.IsNullOrEmpty(previousId))
            {
                for (int i = 0; i < cb.Items.Count; i++)
                {
                    DeviceChoiceItem item = cb.Items[i] as DeviceChoiceItem;
                    if (item != null && string.Equals(item.Id, previousId, StringComparison.OrdinalIgnoreCase)) { cb.SelectedIndex = i; return; }
                }
            }
            cb.SelectedIndex = (defaultIdx >= 0 && defaultIdx < cb.Items.Count) ? defaultIdx : 0;
        }

        private DeviceChoiceItem BuildDeviceChoiceItem(AudioDeviceInfo dev)
        {
            return new DeviceChoiceItem
            {
                Id = dev.Id ?? "",
                FriendlyName = dev.FriendlyName ?? L("(Desconocido)", "(Unknown)"),
                IsActive = dev.IsActive,
                DisplayText = dev.FriendlyName ?? L("(Desconocido)", "(Unknown)"),
                StatusTag = dev.IsActive ? L("[Conectado]", "[Connected]") : L("[Desconectado]", "[Disconnected]"),
                DotBrush = dev.IsActive ? _greenBrush : _grayDot,
                TagForeground = dev.IsActive ? _greenBrush : _textMuted
            };
        }

        private DeviceChoiceItem BuildOfflineChoiceItem(string id, string name)
        {
            return new DeviceChoiceItem { Id = id ?? "", FriendlyName = name, IsActive = false, DisplayText = name, StatusTag = L("[Desconectado]", "[Disconnected]"), DotBrush = _grayDot, TagForeground = _textMuted };
        }

        private static DetectionChoiceItem CreateDetectionChoice(DetectionMode mode, string profileId, string display, Brush dot, string tag, Brush tagFg)
        {
            return new DetectionChoiceItem { Mode = mode, ProfileId = profileId ?? "", DisplayText = display, DotBrush = dot, StatusTag = tag, TagForeground = tagFg };
        }

        private static string ShortenHuman(string name)
        {
            if (string.IsNullOrEmpty(name)) return L("(Sin nombre)", "(Unnamed)");
            string s = name.Trim();
            int openParen = s.IndexOf('(');
            int closeParen = s.LastIndexOf(')');
            if (openParen > 0 && closeParen > openParen + 2)
            {
                string inner = s.Substring(openParen + 1, closeParen - openParen - 1).Trim();
                if (inner.Length >= 4 && inner.Length <= 32) return inner;
            }
            return s.Length > 34 ? (s.Substring(0, 31) + "...") : s;
        }

        private static bool HasLock(string id, string name)
        {
            return !string.IsNullOrEmpty(id) || !string.IsNullOrEmpty(name);
        }

        private bool IsRuleLocked(PriorityDeviceRule rule, bool isMic)
        {
            if (rule == null) return false;
            string lockId = isMic ? _currentConfig.LockedMicDeviceId : _currentConfig.LockedOutputDeviceId;
            string lockName = isMic ? _currentConfig.LockedMicNameFallback : _currentConfig.LockedOutputNameFallback;
            if (!HasLock(lockId, lockName)) return false;
            return string.Equals(BuildDeviceKey(rule.DeviceId, rule.NameFallback), BuildDeviceKey(lockId, lockName), StringComparison.OrdinalIgnoreCase);
        }

        private void ToggleLockDevice(PriorityDeviceRule rule, bool isMic)
        {
            if (rule == null) return;
            if (IsRuleLocked(rule, isMic))
            {
                UnlockDevice(isMic);
                return;
            }
            if (isMic)
            {
                _currentConfig.LockedMicDeviceId = rule.DeviceId ?? "";
                _currentConfig.LockedMicNameFallback = rule.NameFallback ?? "";
                _currentConfig.AutoSwitchMic = true;
                _chkAutoSwitchMic.IsChecked = true;
            }
            else
            {
                _currentConfig.LockedOutputDeviceId = rule.DeviceId ?? "";
                _currentConfig.LockedOutputNameFallback = rule.NameFallback ?? "";
                _currentConfig.AutoSwitchEnabled = true;
                _chkMasterAuto.IsChecked = true;
            }
            UpdateCollapsibles();
            RenderOutputsList();
            RenderMicList();
            TriggerAutoSave();
        }

        private void UnlockDevice(bool isMic)
        {
            if (isMic)
            {
                _currentConfig.LockedMicDeviceId = "";
                _currentConfig.LockedMicNameFallback = "";
            }
            else
            {
                _currentConfig.LockedOutputDeviceId = "";
                _currentConfig.LockedOutputNameFallback = "";
            }
            UpdateCollapsibles();
            RenderOutputsList();
            RenderMicList();
            TriggerAutoSave();
        }

        private static string BuildDeviceKey(string deviceId, string nameFallback)
        {
            return !string.IsNullOrEmpty(deviceId) ? ("ID:" + deviceId.Trim()) : ("NAME:" + (nameFallback ?? "").Trim());
        }

        private static List<AudioDeviceInfo> SafeGetRenderEndpoints()
        {
            try { List<AudioDeviceInfo> l = AudioEngine.GetRenderEndpoints(true); return l ?? new List<AudioDeviceInfo>(); } catch { return new List<AudioDeviceInfo>(); }
        }

        private static List<AudioDeviceInfo> SafeGetCaptureEndpoints()
        {
            try { List<AudioDeviceInfo> l = AudioEngine.GetCaptureEndpoints(true); return l ?? new List<AudioDeviceInfo>(); } catch { return new List<AudioDeviceInfo>(); }
        }

        private static AudioDeviceInfo SafeGetDefaultConsole() { try { return AudioEngine.GetDefaultEndpoint(0); } catch { return null; } }
        private static AudioDeviceInfo SafeGetDefaultCapture() { try { return AudioEngine.GetDefaultCaptureEndpoint(0); } catch { return null; } }
        private static bool SafeIsStartupEnabled() { try { return ConfigStore.IsStartupEnabled(); } catch { return false; } }

        private static List<PriorityDeviceRule> CloneRuleList(List<PriorityDeviceRule> src)
        {
            List<PriorityDeviceRule> list = new List<PriorityDeviceRule>();
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
            {
                PriorityDeviceRule r = src[i];
                if (r == null) continue;
                list.Add(new PriorityDeviceRule { DeviceId = r.DeviceId ?? "", NameFallback = r.NameFallback ?? "", DetectionMode = r.DetectionMode, HidProfileId = r.HidProfileId ?? "", Enabled = r.Enabled });
            }
            return list;
        }

        private static List<ConditionalRule> CloneCondList(List<ConditionalRule> src)
        {
            List<ConditionalRule> list = new List<ConditionalRule>();
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
            {
                ConditionalRule cr = src[i];
                if (cr == null) continue;
                list.Add(new ConditionalRule { TargetDeviceId = cr.TargetDeviceId ?? "", TargetNameFallback = cr.TargetNameFallback ?? "", Condition = cr.Condition, ReferenceDeviceId = cr.ReferenceDeviceId ?? "", ReferenceNameFallback = cr.ReferenceNameFallback ?? "", Enabled = cr.Enabled });
            }
            return list;
        }

        private static AppConfig CloneConfig(AppConfig src)
        {
            AppConfig copy = new AppConfig();
            if (src == null) return copy;
            copy.HeadsetDeviceId = src.HeadsetDeviceId ?? "";
            copy.HeadsetNameFallback = src.HeadsetNameFallback ?? "";
            copy.SpeakersDeviceId = src.SpeakersDeviceId ?? "";
            copy.SpeakersNameFallback = src.SpeakersNameFallback ?? "";
            copy.DetectionMode = src.DetectionMode;
            copy.HidProfileId = src.HidProfileId ?? "";
            copy.SwitchCommunications = src.SwitchCommunications;
            copy.AutoResetPinnedApps = src.AutoResetPinnedApps;
            copy.PollIntervalMs = src.PollIntervalMs > 0 ? src.PollIntervalMs : 1500;
            copy.AutoSwitchEnabled = src.AutoSwitchEnabled;
            copy.HasCompletedSetup = src.HasCompletedSetup;
            copy.Language = string.IsNullOrEmpty(src.Language) ? "auto" : src.Language;
            copy.AutoSwitchMic = src.AutoSwitchMic;
            copy.PrimaryMicDeviceId = src.PrimaryMicDeviceId ?? "";
            copy.PrimaryMicNameFallback = src.PrimaryMicNameFallback ?? "";
            copy.FallbackMicDeviceId = src.FallbackMicDeviceId ?? "";
            copy.FallbackMicNameFallback = src.FallbackMicNameFallback ?? "";
            copy.HotkeyPreset = string.IsNullOrEmpty(src.HotkeyPreset) ? "Ctrl+Alt+A" : src.HotkeyPreset;
            copy.ShowSwitchNotifications = src.ShowSwitchNotifications;
            copy.LockedOutputDeviceId = src.LockedOutputDeviceId ?? "";
            copy.LockedOutputNameFallback = src.LockedOutputNameFallback ?? "";
            copy.LockedMicDeviceId = src.LockedMicDeviceId ?? "";
            copy.LockedMicNameFallback = src.LockedMicNameFallback ?? "";
            copy.PriorityDevices = CloneRuleList(src.PriorityDevices);
            copy.ConditionalRules = CloneCondList(src.ConditionalRules);
            copy.MicPriorityDevices = CloneRuleList(src.MicPriorityDevices);
            copy.MicConditionalRules = CloneCondList(src.MicConditionalRules);
            return copy;
        }

        private static Brush CreateBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static Brush CreateBrush(byte r, byte g, byte b, byte a)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}

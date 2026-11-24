using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CalibOperatorCLI_Example
{
    public partial class MainWindow : Window
    {
        private const string LastFlowFileName = "last_flow_path.txt";
        private const string OpenFlowTabsFileName = "open_flow_tabs.json";

        private sealed class FlowTabsSessionFile
        {
            public int ActiveIndex { get; set; }
            public List<string?> Tabs { get; set; } = new();
        }

        private static readonly JsonSerializerOptions FlowSessionJsonOptions = new()
        {
            WriteIndented = true
        };
        private PlcPage _plcPage;
        private ControllerLightPage _controllerLightPage;
        private HistogramPage _histogramPage;
        private FlowHostPage _flowHostPage;
        private YoloSegTrainPage _yoloSegTrainPage;
        private HalconDlSegPage _halconDlSegPage;
        private SamTrainPage _samTrainPage;
        private HalconShapeModelPage _halconShapeModelPage;
        private OperatorProductionPage _operatorProductionPage;

        public FlowHostPage FlowHost => _flowHostPage;

        /// <summary>PLC 页急停线圈置位/复位（流程运行/停止不再调用）。</summary>
        public bool TrySetPlcEstop(bool on, out string detail) => _plcPage.TrySetEstop(on, out detail);

        public MainWindow()
        {
            InitializeComponent();

            MainFrame.Navigated += (_, e) =>
            {
                if (e.Content is FlowHostPage host)
                    host.RefreshActiveFlowConnections();
            };

            // 海康 SDK：进程级初始化一次（流程编排 camera_loop 等会创建独立 CameraService）
            try
            {
                CameraService.InitializeSDK();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"相机 SDK 初始化失败: {ex.Message}", "警告", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _plcPage = new PlcPage();
            _controllerLightPage = new ControllerLightPage();
            _histogramPage = new HistogramPage();
            _flowHostPage = new FlowHostPage();
            _flowHostPage.FlowLoaded += _ => SaveFlowSession();
            _flowHostPage.OpenTabsChanged += SaveFlowSession;
            _yoloSegTrainPage = new YoloSegTrainPage();
            _halconDlSegPage = new HalconDlSegPage();
            _samTrainPage = new SamTrainPage();
            _halconShapeModelPage = new HalconShapeModelPage();
            _operatorProductionPage = new OperatorProductionPage(this);

            AppSession.Current.RoleChanged += ApplyRoleToNavigation;
            ApplyRoleToNavigation();
            UpdateRoleCaption();

            RestoreLastNavigationTab();
            TryRestoreFlowSessionOnStartup();
            _flowHostPage.RefreshActiveFlowConnections();
            _flowHostPage.ApplyRolePolicy(AppSession.Current.Role);
            _plcPage.ApplyRolePolicy(AppSession.Current.Role);
        }

        protected override void OnClosed(EventArgs e)
        {
            SaveCurrentPageSession();
            SaveNavigationTab();
            try { _halconShapeModelPage?.ReleaseRuntimeResources(); } catch { /* ignored */ }
            base.OnClosed(e);
            try { CameraService.FinalizeSDK(); } catch { /* ignored */ }
        }

        private void NavigateTo(Page page)
        {
            SaveCurrentPageSession();
            MainFrame.Navigate(page);
            SaveNavigationTab(page);
        }

        private void SaveCurrentPageSession()
        {
            switch (MainFrame.Content)
            {
                case PlcPage:
                    _plcPage.SaveSession();
                    break;
                case ControllerLightPage:
                    _controllerLightPage.SaveSession();
                    break;
                case HistogramPage:
                    _histogramPage.SaveSession();
                    break;
                case FlowHostPage:
                    _flowHostPage.ActiveFlowOrFirst()?.SaveToolbarDefaultsToStore();
                    SaveFlowSession();
                    break;
                case YoloSegTrainPage:
                    _yoloSegTrainPage.SaveSession();
                    break;
                case HalconDlSegPage:
                    _halconDlSegPage.SaveSession();
                    break;
                case SamTrainPage:
                    _samTrainPage.SaveSession();
                    break;
                case HalconShapeModelPage:
                    _halconShapeModelPage.SaveSession();
                    break;
                case OperatorProductionPage:
                    break;
            }
        }

        private static string TabKeyFromPage(Page page) => page switch
        {
            OperatorProductionPage => "Operator",
            PlcPage => "Plc",
            ControllerLightPage => "Controller",
            FlowHostPage => "Flow",
            HistogramPage => "Histogram",
            YoloSegTrainPage => "YoloSeg",
            HalconDlSegPage => "HalconDlSeg",
            SamTrainPage => "SamOnnx",
            HalconShapeModelPage => "HalconShapeModel",
            _ => "Operator"
        };

        private void SaveNavigationTab(Page? activePage = null)
        {
            try
            {
                Page page = activePage ?? (MainFrame.Content as Page) ?? _operatorProductionPage;
                var s = new AppNavigationUiSettings { LastTab = TabKeyFromPage(page) };
                s.Save();
            }
            catch
            {
                // 非关键
            }
        }

        private static bool CanRestoreTabForCurrentRole(string tab)
        {
            var role = AppSession.Current.Role;
            return tab switch
            {
                "Flow" => AppRolePermissions.CanOpenFlowEditor(role),
                "HalconShapeModel" => AppRolePermissions.CanOpenShapeTemplate(role),
                "Controller" => AppRolePermissions.CanOpenLightController(role),
                "Histogram" or "YoloSeg" or "HalconDlSeg" or "SamOnnx" =>
                    AppRolePermissions.CanOpenAdvancedTools(role),
                _ => true
            };
        }

        /// <summary>切到无权限角色后，离开当前工程页，避免仍停在上次视觉用户打开的页面。</summary>
        private void EnsureCurrentPageAllowedForRole()
        {
            string tab = TabKeyFromPage(MainFrame.Content as Page ?? _operatorProductionPage);
            if (CanRestoreTabForCurrentRole(tab))
                return;

            NavigateTo(_operatorProductionPage);
            HighlightTab("Operator");
            _operatorProductionPage.RefreshCardUi();
        }

        private void RestoreLastNavigationTab()
        {
            string tab = AppNavigationUiSettings.Load().LastTab;
            if (string.IsNullOrWhiteSpace(tab) || !CanRestoreTabForCurrentRole(tab))
                tab = "Operator";

            switch (tab)
            {
                case "Operator":
                    NavigateTo(_operatorProductionPage);
                    HighlightTab("Operator");
                    _operatorProductionPage.RefreshCardUi();
                    break;
                case "Plc":
                    NavigateTo(_plcPage);
                    HighlightTab("Plc");
                    break;
                case "Controller":
                    NavigateTo(_controllerLightPage);
                    HighlightTab("Controller");
                    break;
                case "Histogram":
                    NavigateTo(_histogramPage);
                    HighlightTab("Histogram");
                    break;
                case "YoloSeg":
                    NavigateTo(_yoloSegTrainPage);
                    HighlightTab("YoloSeg");
                    break;
                case "HalconDlSeg":
                    NavigateTo(_halconDlSegPage);
                    HighlightTab("HalconDlSeg");
                    break;
                case "SamOnnx":
                    NavigateTo(_samTrainPage);
                    HighlightTab("SamOnnx");
                    break;
                case "HalconShapeModel":
                    NavigateTo(_halconShapeModelPage);
                    HighlightTab("HalconShapeModel");
                    _halconShapeModelPage.RestoreSessionOnShow();
                    break;
                default:
                    NavigateTo(_flowHostPage);
                    HighlightTab("Flow");
                    break;
            }
        }

        private void HighlightTab(string tab)
        {
            var activeBg = new SolidColorBrush(Color.FromRgb(0x2C, 0x35, 0x44));
            var activeFg = new SolidColorBrush(Color.FromRgb(0x7E, 0xC8, 0xE3));
            var normalFg = new SolidColorBrush(Color.FromRgb(0xEC, 0xEF, 0xF1));

            foreach (var btn in new[] { NavOperator, NavPlc, NavController, NavFlow, NavHalconShapeModel, NavAdvanced })
            {
                btn.Background = Brushes.Transparent;
                btn.Foreground = normalFg;
            }

            Button? activeBtn = tab switch
            {
                "Operator" => NavOperator,
                "Plc" => NavPlc,
                "Controller" => NavController,
                "Flow" => NavFlow,
                "HalconShapeModel" => NavHalconShapeModel,
                "Histogram" or "YoloSeg" or "HalconDlSeg" or "SamOnnx" => NavAdvanced,
                _ => NavOperator
            };

            activeBtn.Background = activeBg;
            activeBtn.Foreground = activeFg;
        }

        private void NavAdvanced_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is Button btn && btn.ContextMenu != null)
            {
                btn.ContextMenu.PlacementTarget = btn;
                btn.ContextMenu.Placement = PlacementMode.Bottom;
                btn.ContextMenu.IsOpen = true;
            }
        }

        private void NavOperator_Click(object sender, RoutedEventArgs e)
        {
            NavigateTo(_operatorProductionPage);
            HighlightTab("Operator");
            _operatorProductionPage.RefreshCardUi();
        }

        private void NavPlc_Click(object sender, RoutedEventArgs e)
        {
            NavigateTo(_plcPage);
            HighlightTab("Plc");
        }

        private void NavController_Click(object sender, RoutedEventArgs e)
        {
            if (!AppRolePermissions.CanOpenLightController(AppSession.Current.Role))
            {
                MessageBox.Show("光源调试需要视觉或管理员权限。", "权限不足", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            NavigateTo(_controllerLightPage);
            HighlightTab("Controller");
        }

        private void NavHistogram_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureAdvancedAccess())
                return;

            NavigateTo(_histogramPage);
            HighlightTab("Histogram");
        }

        private void NavFlow_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureEngineeringAccess("流程编排"))
                return;

            NavigateTo(_flowHostPage);
            HighlightTab("Flow");
            _flowHostPage.RefreshActiveFlowConnections();
        }

        private void NavYoloSeg_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureAdvancedAccess())
                return;

            NavigateTo(_yoloSegTrainPage);
            HighlightTab("YoloSeg");
        }

        private void NavHalconDlSeg_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureAdvancedAccess())
                return;

            NavigateTo(_halconDlSegPage);
            HighlightTab("HalconDlSeg");
        }

        private void NavSamOnnx_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureAdvancedAccess())
                return;

            NavigateTo(_samTrainPage);
            HighlightTab("SamOnnx");
        }

        private bool EnsureAdvancedAccess()
        {
            if (AppRolePermissions.CanOpenAdvancedTools(AppSession.Current.Role))
                return true;

            MessageBox.Show(
                "高级功能需要视觉或管理员权限。\n请点击右上角「切换用户」登录。",
                "权限不足",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        private void NavHalconShapeModel_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureEngineeringAccess("形状模板"))
                return;

            NavigateTo(_halconShapeModelPage);
            HighlightTab("HalconShapeModel");
            _halconShapeModelPage.RestoreSessionOnShow();
        }

        private void BtnSwitchUser_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new RoleLoginDialog { Owner = this };
            if (dlg.ShowDialog() != true)
                return;

            ApplyRoleToNavigation();
            UpdateRoleCaption();
            _flowHostPage.ApplyRolePolicy(AppSession.Current.Role);
            _plcPage.ApplyRolePolicy(AppSession.Current.Role);
            _operatorProductionPage.RefreshCardUi();

            EnsureCurrentPageAllowedForRole();
        }

        private void ApplyRoleToNavigation()
        {
            var role = AppSession.Current.Role;
            NavFlow.Visibility = AppRolePermissions.CanOpenFlowEditor(role) ? Visibility.Visible : Visibility.Collapsed;
            NavHalconShapeModel.Visibility = AppRolePermissions.CanOpenShapeTemplate(role) ? Visibility.Visible : Visibility.Collapsed;
            NavAdvanced.Visibility = AppRolePermissions.CanOpenAdvancedTools(role) ? Visibility.Visible : Visibility.Collapsed;
            NavController.Visibility = AppRolePermissions.CanOpenLightController(role) ? Visibility.Visible : Visibility.Collapsed;
            NavPlc.Visibility = Visibility.Visible;
            NavOperator.Visibility = Visibility.Visible;
        }

        private void UpdateRoleCaption()
        {
            TxtCurrentRole.Text = AppSession.Current.RoleDisplayName;
        }

        private bool EnsureEngineeringAccess(string featureName)
        {
            if (AppRolePermissions.CanOpenFlowEditor(AppSession.Current.Role)
                || (featureName == "形状模板" && AppRolePermissions.CanOpenShapeTemplate(AppSession.Current.Role)))
                return true;

            MessageBox.Show(
                $"「{featureName}」需要视觉或管理员权限。\n请点击右上角「切换用户」登录。",
                "权限不足",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        public string? GetSelectedRecipeName() => _flowHostPage.GetSelectedRecipeName();

        /// <summary>流程配方切换后，同步形状模板页「标定与矫正」到该配方全局默认。</summary>
        internal void NotifyRecipeChangedForShapeCalibration()
        {
            try
            {
                _halconShapeModelPage.SyncRecipeGlobalCalibrationFromHost(forceCorrectionParams: true);
            }
            catch
            {
                // 形状页未就绪时忽略
            }
        }

        public async Task<bool> RunSelectedRecipeMainFlowAsync(bool preferNativeEngine = true)
        {
            if (!_flowHostPage.TryLoadSelectedRecipeMainFlow(showErrors: true))
                return false;

            NavigateTo(_flowHostPage);
            return await _flowHostPage.RunActiveFlowAsync(preferNativeEngine);
        }

        public void NavigateToPlcReadOnlySummary()
        {
            NavigateTo(_plcPage);
            HighlightTab("Plc");
        }

        public async Task<bool> RunFlowConfigInBackgroundAsync(
            string flowFilePath,
            bool preferNativeEngine = false,
            string? shapeModelFilePathOverride = null,
            string? deformableModelFilePathOverride = null,
            string? shapeModelFilePathOverrideMatch = null,
            string? deformableModelFilePathOverrideMatch = null,
            string? entryImagePath = null,
            bool passThroughCameraCorrection = false)
        {
            if (string.IsNullOrWhiteSpace(flowFilePath))
                throw new ArgumentException("Flow 文件路径为空", nameof(flowFilePath));
            if (!File.Exists(flowFilePath))
                throw new FileNotFoundException("Flow 文件不存在", flowFilePath);

            NavigateTo(_flowHostPage);
            HighlightTab("Flow");

            var fp = _flowHostPage.ActivateOrOpenFlow(flowFilePath, reload: true, showErrorDialog: false);
            if (fp == null)
                return false;

            SaveFlowSession();
            fp.HalconShapeModelFilePathOverride = shapeModelFilePathOverride;
            fp.HalconShapeModelFilePathOverrideMatch = shapeModelFilePathOverrideMatch;
            fp.HalconDeformableModelFilePathOverride = deformableModelFilePathOverride;
            fp.HalconDeformableModelFilePathOverrideMatch = deformableModelFilePathOverrideMatch;
            if (!string.IsNullOrWhiteSpace(entryImagePath))
                fp.PrepareShapeTemplateTestEntryImage(entryImagePath, passThroughCameraCorrection);
            else
                fp.PassThroughCameraCorrectionOperators = false;
            // Native C++ 引擎不识别托管覆盖路径；有工作模板时必须走托管执行。
            if (!string.IsNullOrWhiteSpace(shapeModelFilePathOverride)
                || !string.IsNullOrWhiteSpace(deformableModelFilePathOverride)
                || passThroughCameraCorrection)
                preferNativeEngine = false;
            fp.MirrorErrorsToStderr = true;
            fp.TraceEnginePathToConsole = true;
            HalconShapeMatchGridDiagnostics.EnableForFlowFile(flowFilePath, mirrorConsole: true);
            try
            {
                try { Console.WriteLine($"[GridFilter] 诊断日志: {HalconShapeMatchGridDiagnostics.LogFilePath}"); } catch { /* ignore */ }
                return await fp.RunAllAsync(clearLog: true, preferNativeEngine: preferNativeEngine);
            }
            finally
            {
                fp.HalconShapeModelFilePathOverride = null;
                fp.HalconShapeModelFilePathOverrideMatch = null;
                fp.HalconDeformableModelFilePathOverride = null;
                fp.HalconDeformableModelFilePathOverrideMatch = null;
                fp.PassThroughCameraCorrectionOperators = false;
                fp.MirrorErrorsToStderr = false;
                fp.TraceEnginePathToConsole = false;
                HalconShapeMatchGridDiagnostics.Disable();
            }
        }

        private static string GetAppDataRecordPath(string fileName)
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppProduct.AppDataFolderName);
            return Path.Combine(dir, fileName);
        }

        private static void EnsureAppDataDirectory()
        {
            string? parent = Path.GetDirectoryName(GetAppDataRecordPath(OpenFlowTabsFileName));
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);
        }

        private void SaveFlowSession()
        {
            try
            {
                var snapshot = _flowHostPage.GetSessionSnapshot();
                EnsureAppDataDirectory();

                var dto = new FlowTabsSessionFile
                {
                    ActiveIndex = snapshot.ActiveIndex,
                    Tabs = snapshot.Tabs.ToList()
                };
                File.WriteAllText(
                    GetAppDataRecordPath(OpenFlowTabsFileName),
                    JsonSerializer.Serialize(dto, FlowSessionJsonOptions));

                string? activePath = snapshot.ActiveIndex >= 0 && snapshot.ActiveIndex < snapshot.Tabs.Count
                    ? snapshot.Tabs[snapshot.ActiveIndex]
                    : snapshot.Tabs.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
                SaveLastFlowPath(activePath);
            }
            catch
            {
                // 非关键流程，忽略持久化失败
            }
        }

        private static void SaveLastFlowPath(string? flowPath)
        {
            if (string.IsNullOrWhiteSpace(flowPath)) return;
            try
            {
                string full = Path.GetFullPath(flowPath);
                EnsureAppDataDirectory();
                File.WriteAllText(GetAppDataRecordPath(LastFlowFileName), full);
            }
            catch
            {
                // 非关键流程，忽略持久化失败
            }
        }

        private static FlowTabsSessionFile? TryReadFlowSession()
        {
            try
            {
                string recordPath = GetAppDataRecordPath(OpenFlowTabsFileName);
                if (File.Exists(recordPath))
                {
                    var dto = JsonSerializer.Deserialize<FlowTabsSessionFile>(File.ReadAllText(recordPath), FlowSessionJsonOptions);
                    if (dto?.Tabs != null && dto.Tabs.Count > 0)
                        return dto;
                }

                string? legacy = TryReadLastFlowPath();
                if (!string.IsNullOrWhiteSpace(legacy))
                {
                    return new FlowTabsSessionFile
                    {
                        ActiveIndex = 0,
                        Tabs = new List<string?> { legacy }
                    };
                }
            }
            catch
            {
                // ignored
            }

            return null;
        }

        private static string? TryReadLastFlowPath()
        {
            try
            {
                string recordPath = GetAppDataRecordPath(LastFlowFileName);
                if (!File.Exists(recordPath)) return null;
                string path = File.ReadAllText(recordPath).Trim();
                if (string.IsNullOrWhiteSpace(path)) return null;
                return path;
            }
            catch
            {
                return null;
            }
        }

        private void TryRestoreFlowSessionOnStartup()
        {
            _flowHostPage.InitializeRecipes();

            var session = TryReadFlowSession();
            bool noRestorableTabs = session == null
                || session.Tabs.Count == 0
                || session.Tabs.All(string.IsNullOrWhiteSpace);

            if (noRestorableTabs)
            {
                string? mainPath = FlowRecipeCatalog.TryGetSelectedMainFlowPath();
                if (mainPath != null)
                    _flowHostPage.RestoreOpenFlows(new[] { mainPath }, 0);
                else
                    _flowHostPage.RestoreOpenFlows(Array.Empty<string?>(), 0);
            }
            else
            {
                _flowHostPage.RestoreOpenFlows(session!.Tabs, session.ActiveIndex);
            }

            _flowHostPage.SyncRecipeFromActiveTab();
        }
    }
}

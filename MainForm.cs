using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KioskSetup
{
    public partial class MainForm : Form
    {
        internal enum ApplyScopeChoice
        {
            FullApply,
            HomepageOnly,
            WhitelistOnly,
            HomepageAndWhitelist
        }

        internal enum OperationalSituation
        {
            InitialPending,
            ProtectedOrUnavailable,
            FreshBlankForFirstApply,
            UnenabledValidPreservedWithEntry,
            UnenabledValidPreservedMissingEntry,
            UnenabledInvalidWithOldData,
            ManagedUnifiedValid,
            ManagedUnifiedInvalidWithOldData
        }

        private readonly string _kioskDirectory;
        private readonly string _settingsPath;
        private readonly bool _isAdmin;
        private readonly WindowsVersionInfo _winInfo;
        private readonly List<string> _operationLogs = new List<string>();

        private KioskSettings _settings;
        private KioskSettings _persistedSettingsSnapshot;
        private KioskSettingsLoadResult _lastSettingsLoad;
        private KioskAccessResult _lastAccessQuery;
        private EdgePolicySnapshot _lastGpoSnapshot;
        private string _lastGpoError;
        private MachineUrlBlocklistCheckResult _lastPreflightCheck;

        // In-memory only (never persisted): pending website/custom-HTML source & candidate rules awaiting Update/Apply
        private WebsiteImportValidation _pendingWebsiteSource;
        private List<string> _pendingWebsiteConfirmedRules;
        private string _pendingCustomHtmlPath;
        private List<string> _pendingCustomConfirmedRules;
        private string _persistedHomepageMode;

        private bool _isBusy;
        private bool _isApplyingSettings;
        private bool _envExpanded;
        private bool _derivedWhitelistExpanded;
        private bool _resizingEntriesColumns;
        private int _activePageIndex;
        private bool _initialSettingsLoadFailed;
        private bool _initialQueryStarted;
        private bool _startupGateEvaluated;
        private const string InvalidNullRuleDisplayMarker = "(無效項目：null)";
        private const string InvalidBlankRuleDisplayMarker = "(無效項目：空白)";

        private bool _isBlockingStartupState;
        private bool _sessionWriteLock;
        private bool _suppressClosingBlock;

        public MainForm()
            : this(null)
        {
        }

        public MainForm(string kioskDirectoryOverride)
        {
            InitializeComponent();
            AdjustRestoredWindowSizeToWorkingArea();

            _kioskDirectory = string.IsNullOrWhiteSpace(kioskDirectoryOverride)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectoryOverride);
            _settingsPath = KioskSettings.GetSettingsPath(_kioskDirectory);
            _isAdmin = KioskAccess.IsAdministrator();
            _winInfo = KioskAccess.GetWindowsVersionInfo();

            WireEvents();
            LoadEnvironmentInfo();
            _initialSettingsLoadFailed = LoadSettingsFromDisk();
            _isBlockingStartupState = _isAdmin;
            SwitchPage(0);
            UpdateActionEligibilityUi();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_initialQueryStarted)
            {
                _initialQueryStarted = true;
                RefreshLiveStatusAsync(_initialSettingsLoadFailed);
            }
        }

        private void AdjustRestoredWindowSizeToWorkingArea()
        {
            try
            {
                Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                int targetW = Math.Min(1160, Math.Max(MinimumSize.Width, wa.Width - 24));
                int targetH = Math.Min(680, Math.Max(MinimumSize.Height, wa.Height - 24));
                this.Size = new Size(targetW, targetH);
            }
            catch
            {
                // Keep default size if screen query fails.
            }
        }

        internal bool ShouldBlockWindowClose(CloseReason reason)
        {
            return !_suppressClosingBlock && _isBusy && reason == CloseReason.UserClosing;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (ShouldBlockWindowClose(e.CloseReason))
            {
                e.Cancel = true;
                MessageBox.Show(
                    this,
                    "目前正在執行作業，請等待操作完成後再關閉視窗。",
                    "作業執行中",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
            base.OnFormClosing(e);
        }

        private void WireEvents()
        {
            // Navigation
            btnNavOverview.Click += delegate { SwitchPage(0); };
            btnNavHomepage.Click += delegate { SwitchPage(1); };
            btnNavWhitelist.Click += delegate { SwitchPage(2); };
            btnNavSettings.Click += delegate { SwitchPage(3); };

            WireClickableSubtree(cardQuickHomepage, delegate { SwitchPage(1); });
            WireClickableSubtree(cardQuickWhitelist, delegate { SwitchPage(2); });
            WireClickableSubtree(cardQuickSettings, delegate { SwitchPage(3); });
            WireClickableSubtree(pnlEnvHeader, delegate { ToggleEnvDetails(); });
            WireClickableSubtree(pnlDerivedHeader, delegate { ToggleDerivedWhitelist(); });

            // Top / Sidebar utilities
            btnRestartAdmin.Click += delegate { RestartAsAdministrator(); };
            btnOverviewRestartAdmin.Click += delegate { RestartAsAdministrator(); };
            btnRefreshStatus.Click += delegate { RefreshLiveStatusAsync(); };
            btnRemoveKiosk.Click += delegate { StartRemoveWorkflow(); };
            btnOpenDiagnostics.Click += delegate { ShowDiagnosticsDialog(0); };
            lnkEnvDiagnostics.LinkClicked += delegate { ShowDiagnosticsDialog(0); };
            lnkSettingsDiagnostics.LinkClicked += delegate { ShowDiagnosticsDialog(1); };
            btnOpenLogs.Click += delegate { ShowLogsDialog(); };

            // Unified bottom action bar
            btnSaveOnly.Click += delegate { SaveSettingsOnlyWithFeedback(); };
            btnApplyUnified.Click += delegate { StartUnifiedApplyWorkflow(); };

            // Homepage page
            btnUpdateHomepage.Click += delegate { UpdateHomepageFromDesignPage(); };
            btnOpenKioskDir.Click += delegate { OpenKioskDirectory(); };
            lvEntries.SizeChanged += delegate { ResizeEntriesColumns(); };
            rdoModeTemplate.CheckedChanged += delegate
            {
                if (_isApplyingSettings || _isBusy) return;
                if (rdoModeTemplate.Checked)
                {
                    if (rdoModeCustomHtml.Checked) rdoModeCustomHtml.Checked = false;
                    if (rdoModeWebsite.Checked) rdoModeWebsite.Checked = false;
                    UpdateHomepageModeUi();
                }
            };
            rdoModeCustomHtml.CheckedChanged += delegate
            {
                if (_isApplyingSettings || _isBusy) return;
                if (rdoModeCustomHtml.Checked)
                {
                    if (rdoModeTemplate.Checked) rdoModeTemplate.Checked = false;
                    if (rdoModeWebsite.Checked) rdoModeWebsite.Checked = false;
                    UpdateHomepageModeUi();
                }
            };
            rdoModeWebsite.CheckedChanged += delegate
            {
                if (_isApplyingSettings || _isBusy) return;
                if (rdoModeWebsite.Checked)
                {
                    if (rdoModeTemplate.Checked) rdoModeTemplate.Checked = false;
                    if (rdoModeCustomHtml.Checked) rdoModeCustomHtml.Checked = false;
                    UpdateHomepageModeUi();
                }
            };
            WireClickableSubtree(pnlModeTemplateCard, delegate { if (!_isBusy) rdoModeTemplate.Checked = true; });
            WireClickableSubtree(pnlModeCustomCard, delegate { if (!_isBusy) rdoModeCustomHtml.Checked = true; });
            WireClickableSubtree(pnlModeWebsiteCard, delegate { if (!_isBusy) rdoModeWebsite.Checked = true; });

            btnImportWebsiteFolder.Click += delegate { PickWebsiteFolder(); };
            btnImportWebsiteZip.Click += delegate { PickWebsiteZip(); };
            btnOpenWebsiteDir.Click += delegate { OpenWebsiteDirectory(); };
            btnClearPendingWebsite.Click += delegate { ClearPendingWebsiteSource(); };
            btnRemoveWebsiteRule.Click += delegate { RemoveSelectedWebsiteRule(); };

            btnChooseBg.Click += delegate { PickEmbeddedImage(true); };
            btnClearBg.Click += delegate { if (_isBusy) return; _settings.BackgroundImageDataUri = string.Empty; UpdateImageLabels(); };
            btnChooseLogo.Click += delegate { PickEmbeddedImage(false); };
            btnClearLogo.Click += delegate { if (_isBusy) return; _settings.LogoImageDataUri = string.Empty; UpdateImageLabels(); };

            btnEntryAdd.Click += delegate { AddEntry(); };
            btnEntryEdit.Click += delegate { EditSelectedEntry(); };
            lvEntries.DoubleClick += delegate { EditSelectedEntry(); };
            btnEntryDelete.Click += delegate { DeleteSelectedEntry(); };
            btnEntryUp.Click += delegate { MoveSelectedEntry(-1); };
            btnEntryDown.Click += delegate { MoveSelectedEntry(1); };

            btnImportCustomHtml.Click += delegate { ImportCustomHtml(); };
            btnClearPendingCustomHtml.Click += delegate { ClearPendingCustomHtmlSource(); };
            btnRemoveCustomRule.Click += delegate { RemoveSelectedCustomRule(); };
            btnCopyAiPrompt.Click += delegate { CopyAiPromptToClipboard(); };
            btnExportAiPrompt.Click += delegate { ExportAiPromptToFile(); };
            btnViewAiPrompt.Click += delegate { ShowAiPromptDialog(); };

            // Whitelist page
            btnWhitelistHelp.Click += delegate { ShowWhitelistHelpDialog(); };
            btnImportWhitelistTxt.Click += delegate { ImportWhitelistTxt(); };
            txtManualRules.TextChanged += delegate
            {
                if (_isApplyingSettings || _isBusy) return;
                RefreshWhitelistPreviewFromUi();
                UpdateOverviewQuickSummaries();
            };

            // Settings page
            txtDisplayName.TextChanged += delegate { if (_isApplyingSettings || _isBusy) return; UpdateOverviewQuickSummaries(); };
            numIdleMinutes.ValueChanged += delegate { if (_isApplyingSettings || _isBusy) return; UpdateOverviewQuickSummaries(); };
            cboEdgeScale.SelectedIndexChanged += delegate { if (_isApplyingSettings || _isBusy) return; UpdateOverviewQuickSummaries(); };
        }

        private static void WireClickableSubtree(Control root, Action onClick)
        {
            root.Click += delegate { onClick(); };
            for (int i = 0; i < root.Controls.Count; i++)
            {
                Control child = root.Controls[i];
                if (!(child is RadioButton) && !(child is Button) && !(child is LinkLabel))
                {
                    WireClickableSubtree(child, onClick);
                }
            }
        }

        internal void SwitchPage(int index)
        {
            if (_isBusy) return;
            _activePageIndex = index;
            pageOverview.Visible = (index == 0);
            pageHomepage.Visible = (index == 1);
            pageWhitelist.Visible = (index == 2);
            pageSettings.Visible = (index == 3);

            Button[] navButtons = new Button[] { btnNavOverview, btnNavHomepage, btnNavWhitelist, btnNavSettings };
            for (int i = 0; i < navButtons.Length; i++)
            {
                bool active = (i == index);
                navButtons[i].BackColor = active ? ColPrimarySoft : ColSurface;
                navButtons[i].ForeColor = active ? ColPrimary : ColText;
                navButtons[i].Font = new Font(
                    "Microsoft JhengHei UI",
                    11F,
                    active ? FontStyle.Bold : FontStyle.Regular,
                    GraphicsUnit.Point,
                    136);
                if (active)
                {
                    pnlNavIndicator.Location = new Point(navButtons[i].Left, navButtons[i].Top + 7);
                    pnlNavIndicator.Height = navButtons[i].Height - 14;
                    pnlNavIndicator.BringToFront();
                }
            }

            pnlContentHost.AutoScrollPosition = new Point(0, 0);
            if (index == 0)
            {
                UpdateOverviewQuickSummaries();
            }
            else if (index == 1)
            {
                ResizeEntriesColumns();
            }
            else if (index == 2)
            {
                RefreshWhitelistPreviewFromUi();
            }
        }

        internal void ToggleEnvDetails()
        {
            _envExpanded = !_envExpanded;
            pnlEnvDetails.Visible = _envExpanded;
            lblEnvToggle.Text = _envExpanded ? "收合細節 ▴" : "展開細節 ▾";
        }

        internal void ToggleDerivedWhitelist()
        {
            _derivedWhitelistExpanded = !_derivedWhitelistExpanded;
            pnlDerivedBody.Visible = _derivedWhitelistExpanded;
            lblDerivedToggle.Text = _derivedWhitelistExpanded ? "收合 ▴" : "展開查看 ▾";
        }

        private void LoadEnvironmentInfo()
        {
            if (_isAdmin)
            {
                lblAdminBadge.Text = "系統管理員";
                lblAdminBadge.BackColor = ColSuccessBg;
                lblAdminBadge.ForeColor = ColSuccess;
                SetBoxBorderColor(lblAdminBadge, ColSuccessBorder);
                btnRestartAdmin.Visible = false;
                btnOverviewRestartAdmin.Visible = false;
            }
            else
            {
                lblAdminBadge.Text = "一般權限（僅檢視）";
                lblAdminBadge.BackColor = ColWarnBg;
                lblAdminBadge.ForeColor = ColWarn;
                SetBoxBorderColor(lblAdminBadge, ColWarnBorder);
                btnRestartAdmin.Visible = true;
                btnOverviewRestartAdmin.Visible = true;
            }

            string edgePath = KioskAccess.FindEdgeExecutablePath();
            bool hasEdge = !string.IsNullOrEmpty(edgePath);
            bool dirExists = Directory.Exists(_kioskDirectory);
            bool envQualified = _winInfo.IsSupported && hasEdge;

            lblEnvOsCardDesc.Text = _winInfo.IsSupported
                ? _winInfo.FormatSummary()
                : (_winInfo.FormatSummary() + "（不支援）");
            lblEnvOsCardDesc.ForeColor = _winInfo.IsSupported ? ColSecondary : ColDanger;

            lblEnvEdgeCardDesc.Text = hasEdge ? "已偵測到本機 Microsoft Edge" : "找不到 msedge.exe";
            lblEnvEdgeCardDesc.ForeColor = hasEdge ? ColSecondary : ColDanger;

            lblEnvDirCardDesc.Text = dirExists
                ? (_kioskDirectory + "（已建立）")
                : (_kioskDirectory + "（套用時自動建立）");
            lblEnvDirCardDesc.ForeColor = ColSecondary;

            if (envQualified)
            {
                pnlEnvHeader.BackColor = ColSuccessBg;
                SetBoxBorderColor(pnlEnvCard, ColSuccessBorder);
                lblEnvIcon.Text = "✓";
                lblEnvIcon.BackColor = ColSuccess;
                lblEnvHeadline.Text = "本機環境符合使用需求";
                lblEnvHeadline.ForeColor = ColSuccess;
                lblEnvSummary.Text = dirExists
                    ? "（Windows 11・Microsoft Edge・首頁資料夾皆已就緒）"
                    : "（Windows 11・Microsoft Edge 已就緒；首頁資料夾將於首次套用時建立）";
            }
            else
            {
                pnlEnvHeader.BackColor = ColWarnBg;
                SetBoxBorderColor(pnlEnvCard, ColWarnBorder);
                lblEnvIcon.Text = "!";
                lblEnvIcon.BackColor = ColWarn;
                lblEnvHeadline.Text = "本機環境未完全符合使用需求";
                lblEnvHeadline.ForeColor = ColWarn;
                List<string> issues = new List<string>();
                if (!_winInfo.IsSupported) issues.Add("系統版本不支援 Assigned Access");
                if (!hasEdge) issues.Add("找不到 Microsoft Edge");
                lblEnvSummary.Text = "（" + string.Join("；", issues.ToArray()) + "）";
            }

            try
            {
                lblDesktopPathInfo.Text = "目前桌面位置：" + KioskWorkflow.GetAdminDesktopPath();
            }
            catch (Exception ex)
            {
                lblDesktopPathInfo.Text = "無法偵測桌面位置：" + ex.Message;
            }
        }

        private bool LoadSettingsFromDisk()
        {
            _pendingWebsiteSource = null;
            _pendingWebsiteConfirmedRules = null;
            _pendingCustomHtmlPath = null;
            _pendingCustomConfirmedRules = null;

            _lastSettingsLoad = KioskSettings.LoadWithStatus(_settingsPath);
            if (_lastSettingsLoad.IsValid)
            {
                _settings = _lastSettingsLoad.Settings.Clone();
                _persistedSettingsSnapshot = _lastSettingsLoad.Settings.Clone();
                _persistedHomepageMode = _lastSettingsLoad.PersistedHomepageMode;
                ApplySettingsToControls();
                AppendLog("已載入上次儲存的有效設定檔：" + _settingsPath + "（模式=" + _persistedHomepageMode + "）");
                return false;
            }

            _settings = KioskSettings.CreateDefault();
            _persistedSettingsSnapshot = null;
            _persistedHomepageMode = null;
            ApplySettingsToControls();

            if (_lastSettingsLoad.Status == KioskSettingsLoadStatus.NotFound)
            {
                AppendLog("尚未找到 settings.json，介面先載入預設候選值（尚未儲存）。");
                return false;
            }

            AppendLog("settings.json 無法讀取或設定無效（不可作為已儲存模式）：" + (_lastSettingsLoad.Error ?? "未知錯誤"));
            UpdateLatestStatus("設定檔無效或損壞，請依提示清除重設", ColWarn);
            return true;
        }

        internal OperationalSituation EvaluateOperationalSituation()
        {
            if (!_isAdmin)
            {
                return OperationalSituation.ProtectedOrUnavailable;
            }
            if (_lastAccessQuery == null)
            {
                return OperationalSituation.InitialPending;
            }
            if (!_lastAccessQuery.Ok || !_lastAccessQuery.CleanupSucceeded || _lastAccessQuery.OutcomeIndeterminate)
            {
                return OperationalSituation.ProtectedOrUnavailable;
            }
            if (_lastAccessQuery.State == AssignedAccessState.ExternalKiosk)
            {
                return OperationalSituation.ProtectedOrUnavailable;
            }

            bool rootIsEmpty;
            bool rootHasAnyContent;
            string rootInspectErr;
            LauncherManager.InspectKioskDirectoryContent(_kioskDirectory, out rootIsEmpty, out rootHasAnyContent, out rootInspectErr);
            if (!string.IsNullOrEmpty(rootInspectErr))
            {
                return OperationalSituation.ProtectedOrUnavailable;
            }

            bool hasValidSettings = _lastSettingsLoad != null && _lastSettingsLoad.IsValid;
            bool hasValidEntry = LauncherManager.HasValidWebsiteEntry(_kioskDirectory);

            if (_lastAccessQuery.State == AssignedAccessState.None)
            {
                if (hasValidSettings)
                {
                    return hasValidEntry
                        ? OperationalSituation.UnenabledValidPreservedWithEntry
                        : OperationalSituation.UnenabledValidPreservedMissingEntry;
                }
                return rootIsEmpty
                    ? OperationalSituation.FreshBlankForFirstApply
                    : OperationalSituation.UnenabledInvalidWithOldData;
            }

            // ManagedByKioskSetup
            string liveStartUri = GetLiveStartUriFromQuery(_lastAccessQuery);
            if (!KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, liveStartUri))
            {
                return OperationalSituation.ProtectedOrUnavailable;
            }

            if (hasValidSettings)
            {
                return OperationalSituation.ManagedUnifiedValid;
            }
            return rootIsEmpty
                ? OperationalSituation.FreshBlankForFirstApply
                : OperationalSituation.ManagedUnifiedInvalidWithOldData;
        }

        private bool IsBlockingSituation(OperationalSituation sit)
        {
            return sit == OperationalSituation.InitialPending ||
                   sit == OperationalSituation.UnenabledValidPreservedWithEntry ||
                   sit == OperationalSituation.UnenabledValidPreservedMissingEntry ||
                   sit == OperationalSituation.UnenabledInvalidWithOldData ||
                   sit == OperationalSituation.ManagedUnifiedInvalidWithOldData;
        }

        internal static string GetHomepageModeDisplayName(string mode)
        {
            string normalized;
            if (!KioskSettings.TryParseHomepageMode(mode, out normalized))
            {
                return "無法確認";
            }
            if (string.Equals(normalized, KioskSettings.ModeCustomHtml, StringComparison.Ordinal))
            {
                return "匯入自訂網頁 (HTML)";
            }
            if (string.Equals(normalized, KioskSettings.ModeWebsiteDirectory, StringComparison.Ordinal))
            {
                return "完整本地網站";
            }
            return "內建範本";
        }

        internal string GetSelectedHomepageModeFromUi()
        {
            if (rdoModeWebsite != null && rdoModeWebsite.Checked)
            {
                return KioskSettings.ModeWebsiteDirectory;
            }
            if (rdoModeCustomHtml != null && rdoModeCustomHtml.Checked)
            {
                return KioskSettings.ModeCustomHtml;
            }
            return KioskSettings.ModeTemplate;
        }

        private string GetLiveStartUriFromQuery(KioskAccessResult aa)
        {
            if (aa == null || !aa.Ok || aa.State != AssignedAccessState.ManagedByKioskSetup || string.IsNullOrWhiteSpace(aa.ConfigurationXml))
            {
                return null;
            }
            string edgeArgs = KioskAccess.ExtractEdgeArgumentsFromXml(aa.ConfigurationXml);
            return KioskAccess.ExtractKioskStartUrlFromArguments(edgeArgs);
        }

        private string GetLiveRequiredAllowlistRuleFromQuery(KioskAccessResult aa)
        {
            string liveStartUri = GetLiveStartUriFromQuery(aa);
            return KioskAccess.DeriveRequiredAllowlistRuleForStartUri(_kioskDirectory, liveStartUri, _persistedHomepageMode);
        }

        private string GetForbiddenLocalAllowlistRuleForPersistedMode()
        {
            string validMode;
            if (!KioskSettings.TryParseHomepageMode(_persistedHomepageMode, out validMode))
            {
                return null;
            }
            if (string.Equals(validMode, KioskSettings.ModeWebsiteDirectory, StringComparison.Ordinal))
            {
                return KioskAccess.GetHomepageFileUri(_kioskDirectory);
            }
            return KioskAccess.GetWebsiteDirectoryUri(_kioskDirectory);
        }

        internal List<string> GetEffectiveConfirmedRulesForUiMode(string uiMode)
        {
            string normalized = KioskSettings.NormalizeHomepageMode(uiMode);
            if (KioskSettings.IsCustomHtmlMode(normalized))
            {
                if (!string.IsNullOrWhiteSpace(_pendingCustomHtmlPath))
                {
                    return _pendingCustomConfirmedRules != null
                        ? new List<string>(_pendingCustomConfirmedRules)
                        : new List<string>();
                }
                if (!string.IsNullOrEmpty(_persistedHomepageMode) &&
                    KioskSettings.IsCustomHtmlMode(_persistedHomepageMode) &&
                    _settings != null &&
                    _settings.CustomHtmlConfirmedRules != null)
                {
                    return new List<string>(_settings.CustomHtmlConfirmedRules);
                }
                return new List<string>();
            }
            if (KioskSettings.IsWebsiteMode(normalized))
            {
                if (_pendingWebsiteSource != null)
                {
                    return _pendingWebsiteConfirmedRules != null
                        ? new List<string>(_pendingWebsiteConfirmedRules)
                        : new List<string>();
                }
                if (!string.IsNullOrEmpty(_persistedHomepageMode) &&
                    KioskSettings.IsWebsiteMode(_persistedHomepageMode) &&
                    _settings != null &&
                    _settings.CustomHtmlConfirmedRules != null)
                {
                    return new List<string>(_settings.CustomHtmlConfirmedRules);
                }
                return new List<string>();
            }
            return new List<string>();
        }

        private KioskSettings BuildCandidateSettingsSnapshot()
        {
            ReadControlsIntoSettings();
            KioskSettings candidate = _settings.Clone();
            string uiMode = GetSelectedHomepageModeFromUi();
            candidate.HomepageMode = uiMode;
            if (KioskSettings.IsCustomHtmlMode(uiMode) || KioskSettings.IsWebsiteMode(uiMode))
            {
                candidate.CustomHtmlConfirmedRules = GetEffectiveConfirmedRulesForUiMode(uiMode);
            }
            else
            {
                candidate.CustomHtmlConfirmedRules = new List<string>();
            }
            candidate.Normalize();
            return candidate;
        }

        internal bool HasValidSourceForCurrentMode(out string errorMessage)
        {
            errorMessage = null;
            string uiMode = GetSelectedHomepageModeFromUi();
            bool hasValidPersisted = _lastSettingsLoad != null && _lastSettingsLoad.IsValid;

            if (KioskSettings.IsTemplateMode(uiMode))
            {
                return true;
            }

            if (KioskSettings.IsCustomHtmlMode(uiMode))
            {
                if (!string.IsNullOrWhiteSpace(_pendingCustomHtmlPath))
                {
                    if (!File.Exists(_pendingCustomHtmlPath))
                    {
                        errorMessage = "已選取的自訂 HTML 檔案已不存在，請重新選擇網頁檔或按「取消暫選檔案」。";
                        return false;
                    }
                    if (LauncherManager.IsReparsePoint(_pendingCustomHtmlPath))
                    {
                        errorMessage = "已選取的自訂 HTML 檔案為符號連結，基於安全考量已拒絕使用。";
                        return false;
                    }
                    return true;
                }
                if (hasValidPersisted &&
                    KioskSettings.IsCustomHtmlMode(_persistedHomepageMode) &&
                    LauncherManager.HasValidWebsiteEntry(_kioskDirectory))
                {
                    return true;
                }
                errorMessage = "目前為「匯入自訂網頁 (HTML)」模式，請先於「首頁設計」選擇網頁檔（.html）。";
                return false;
            }

            if (KioskSettings.IsWebsiteMode(uiMode))
            {
                if (_pendingWebsiteSource != null)
                {
                    bool exists = _pendingWebsiteSource.SourceKind == WebsiteImportSourceKind.Folder
                        ? (Directory.Exists(_pendingWebsiteSource.SourcePath) &&
                           File.Exists(Path.Combine(_pendingWebsiteSource.SourcePath, "index.html")))
                        : File.Exists(_pendingWebsiteSource.SourcePath);
                    if (!exists)
                    {
                        errorMessage = "已選取的本地網站來源或其入口 index.html 已不存在，請重新匯入資料夾或 ZIP，或按「取消暫選來源」。";
                        return false;
                    }
                    if (LauncherManager.IsReparsePoint(_pendingWebsiteSource.SourcePath))
                    {
                        errorMessage = "已選取的本地網站來源為符號連結或連接點，基於安全考量已拒絕使用。";
                        return false;
                    }
                    return true;
                }
                if (hasValidPersisted &&
                    KioskSettings.IsWebsiteMode(_persistedHomepageMode) &&
                    LauncherManager.HasValidWebsiteEntry(_kioskDirectory))
                {
                    return true;
                }
                errorMessage = "目前為「完整本地網站」模式，請先於「首頁設計」匯入網站資料夾或 ZIP 壓縮檔。";
                return false;
            }

            return true;
        }

        internal bool IsModeSwitchOrNewSource()
        {
            string uiMode = GetSelectedHomepageModeFromUi();
            if (KioskSettings.IsWebsiteMode(uiMode) && _pendingWebsiteSource != null)
            {
                return true;
            }
            if (KioskSettings.IsCustomHtmlMode(uiMode) && !string.IsNullOrWhiteSpace(_pendingCustomHtmlPath))
            {
                return true;
            }
            if (_lastSettingsLoad == null || !_lastSettingsLoad.IsValid)
            {
                return true;
            }
            return !string.Equals(uiMode, _persistedHomepageMode, StringComparison.OrdinalIgnoreCase);
        }

        internal bool HasUnappliedHomepageSwitchOrImport()
        {
            if (IsModeSwitchOrNewSource())
            {
                return true;
            }

            string sourceErr;
            if (!HasValidSourceForCurrentMode(out sourceErr))
            {
                return true;
            }

            string liveStartUri = GetLiveStartUriFromQuery(_lastAccessQuery);
            if (!string.IsNullOrWhiteSpace(liveStartUri) &&
                !KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, liveStartUri))
            {
                return true;
            }

            return false;
        }

        private void ApplySettingsToControls()
        {
            _isApplyingSettings = true;
            try
            {
                string mode = KioskSettings.NormalizeHomepageMode(_settings.HomepageMode);

                txtDisplayName.Text = _settings.DisplayName;
                int idle = _settings.IdleTimeoutMinutes;
                if (idle < (int)numIdleMinutes.Minimum) idle = (int)numIdleMinutes.Minimum;
                if (idle > (int)numIdleMinutes.Maximum) idle = (int)numIdleMinutes.Maximum;
                numIdleMinutes.Value = idle;
                cboEdgeScale.SelectedIndex = ScalePercentToIndex(_settings.EdgeScalePercent);
                chkDesktopShortcut.Checked = _settings.CreateDesktopShortcut;

                rdoModeTemplate.Checked = KioskSettings.IsTemplateMode(mode);
                rdoModeCustomHtml.Checked = KioskSettings.IsCustomHtmlMode(mode);
                rdoModeWebsite.Checked = KioskSettings.IsWebsiteMode(mode);

                List<string> manualDisplay = new List<string>();
                if (_settings.ManualAllowlist != null)
                {
                    for (int i = 0; i < _settings.ManualAllowlist.Count; i++)
                    {
                        string item = _settings.ManualAllowlist[i];
                        manualDisplay.Add(FormatRuleListBoxDisplay(item));
                    }
                }
                txtManualRules.Text = string.Join(Environment.NewLine, manualDisplay.ToArray());

                txtHpTitle.Text = _settings.Title;
                txtHpSubtitle.Text = _settings.Subtitle;
                txtHpFooter.Text = _settings.FooterText;
                UpdateImageLabels();
                RefreshEntriesListView();
                RefreshCustomConfirmedRulesList();
                UpdateWebsiteUi();
            }
            finally
            {
                _isApplyingSettings = false;
            }

            UpdateHomepageModeUi();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void ReadControlsIntoSettings()
        {
            if (_settings == null)
            {
                _settings = KioskSettings.CreateDefault();
            }
            string dn = (txtDisplayName.Text ?? string.Empty).Trim();
            _settings.DisplayName = dn.Length == 0 ? KioskAccess.DefaultDisplayName : dn;
            _settings.IdleTimeoutMinutes = (int)numIdleMinutes.Value;
            _settings.EdgeScalePercent = IndexToScalePercent(cboEdgeScale.SelectedIndex);
            _settings.CreateDesktopShortcut = chkDesktopShortcut.Checked;

            List<string> manual = new List<string>();
            string[] lines = (txtManualRules.Text ?? string.Empty).Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length == 0) continue;
                if (string.Equals(trimmed, InvalidNullRuleDisplayMarker, StringComparison.Ordinal))
                {
                    manual.Add(null);
                }
                else if (string.Equals(trimmed, InvalidBlankRuleDisplayMarker, StringComparison.Ordinal))
                {
                    manual.Add(string.Empty);
                }
                else
                {
                    manual.Add(trimmed);
                }
            }
            _settings.ManualAllowlist = manual;

            _settings.HomepageMode = GetSelectedHomepageModeFromUi();
            _settings.Title = (txtHpTitle.Text ?? string.Empty).Trim();
            _settings.Subtitle = (txtHpSubtitle.Text ?? string.Empty).Trim();
            _settings.FooterText = (txtHpFooter.Text ?? string.Empty).Trim();
            _settings.Normalize();
        }

        private static int ScalePercentToIndex(int percent)
        {
            switch (percent)
            {
                case 100: return 1;
                case 125: return 2;
                case 150: return 3;
                default: return 0;
            }
        }

        private static int IndexToScalePercent(int index)
        {
            switch (index)
            {
                case 1: return 100;
                case 2: return 125;
                case 3: return 150;
                default: return 0;
            }
        }

        private static string FormatScaleDisplay(int percent)
        {
            switch (percent)
            {
                case 100: return "100%";
                case 125: return "125%";
                case 150: return "150%";
                default: return "跟隨系統";
            }
        }

        internal void SetBusy(bool busy, string statusText)
        {
            SetBusy(busy, statusText, busy ? ColPrimary : ColSuccess);
        }

        internal void SetBusy(bool busy, string statusText, Color statusColor)
        {
            _isBusy = busy;
            this.UseWaitCursor = busy;

            pnlFooterBusyBar.Visible = busy;
            if (busy)
            {
                string busyMsg = string.IsNullOrWhiteSpace(statusText) ? "正在處理中，請稍候……" : statusText;
                lblFooterHint.Font = footerBusyFont;
                lblFooterHint.ForeColor = ColPrimary;
                lblFooterHint.Text = busyMsg;
            }
            else
            {
                lblFooterHint.Font = footerIdleFont;
                lblFooterHint.ForeColor = ColSecondary;
                lblFooterHint.Text = "日常切換模式或重匯來源選 C（或設計頁更新首頁）會同步更新首頁與白名單、不重寫 AA；首次啟用、清空後或變更瀏覽器設定請選 D。";
            }

            UpdateLatestStatus(statusText, statusColor);

            btnRefreshStatus.Enabled = !busy;
            btnOpenKioskDir.Enabled = !busy;
            btnRestartAdmin.Enabled = !busy;
            btnOverviewRestartAdmin.Enabled = !busy;
            btnOpenDiagnostics.Enabled = !busy;
            lnkEnvDiagnostics.Enabled = !busy;
            lnkSettingsDiagnostics.Enabled = !busy;
            btnNavOverview.Enabled = !busy;
            btnNavHomepage.Enabled = !busy;
            btnNavWhitelist.Enabled = !busy;
            btnNavSettings.Enabled = !busy;
            btnWhitelistHelp.Enabled = !busy;
            btnCopyAiPrompt.Enabled = !busy;
            btnExportAiPrompt.Enabled = !busy;
            btnViewAiPrompt.Enabled = !busy;

            UpdateActionEligibilityUi();
        }

        private void UpdateActionEligibilityUi()
        {
            OperationalSituation sit = EvaluateOperationalSituation();
            _isBlockingStartupState = _sessionWriteLock || IsBlockingSituation(sit);

            bool busy = _isBusy;
            bool allowEditing = !busy && !_isBlockingStartupState;

            pnlModeTemplateCard.Enabled = allowEditing;
            pnlModeCustomCard.Enabled = allowEditing;
            pnlModeWebsiteCard.Enabled = allowEditing;
            txtHpTitle.Enabled = allowEditing;
            txtHpSubtitle.Enabled = allowEditing;
            txtHpFooter.Enabled = allowEditing;
            btnChooseBg.Enabled = allowEditing;
            btnChooseLogo.Enabled = allowEditing;
            if (!allowEditing)
            {
                btnClearBg.Enabled = false;
                btnClearLogo.Enabled = false;
            }
            else if (_settings != null)
            {
                UpdateImageLabels();
            }
            btnEntryAdd.Enabled = allowEditing;
            btnEntryEdit.Enabled = allowEditing;
            btnEntryDelete.Enabled = allowEditing;
            btnEntryUp.Enabled = allowEditing;
            btnEntryDown.Enabled = allowEditing;
            lvEntries.Enabled = allowEditing;
            btnImportCustomHtml.Enabled = allowEditing;
            if (btnClearPendingCustomHtml != null)
            {
                btnClearPendingCustomHtml.Visible = !string.IsNullOrWhiteSpace(_pendingCustomHtmlPath);
                btnClearPendingCustomHtml.Enabled = allowEditing && !string.IsNullOrWhiteSpace(_pendingCustomHtmlPath);
            }
            btnRemoveCustomRule.Enabled = allowEditing;
            lstCustomConfirmedRules.Enabled = allowEditing;

            btnImportWebsiteFolder.Enabled = allowEditing;
            btnImportWebsiteZip.Enabled = allowEditing;
            btnRemoveWebsiteRule.Enabled = allowEditing;
            lstWebsiteConfirmedRules.Enabled = allowEditing;
            if (!allowEditing)
            {
                btnOpenWebsiteDir.Enabled = !busy && Directory.Exists(KioskAccess.GetWebsiteDirectory(_kioskDirectory));
                btnClearPendingWebsite.Enabled = false;
            }
            else
            {
                UpdateWebsiteButtonsState();
            }

            txtManualRules.Enabled = allowEditing;
            if (btnImportWhitelistTxt != null)
            {
                btnImportWhitelistTxt.Enabled = allowEditing;
            }
            txtDisplayName.Enabled = allowEditing;
            numIdleMinutes.Enabled = allowEditing;
            cboEdgeScale.Enabled = allowEditing;
            chkDesktopShortcut.Enabled = allowEditing;

            bool canSaveOnly = false;
            bool canUpdateHomepage = false;
            bool canOpenApply = false;

            if (!busy)
            {
                if (!_isAdmin)
                {
                    canSaveOnly = false;
                    canUpdateHomepage = true; // prompts admin
                    canOpenApply = true;      // prompts admin
                }
                else if (_sessionWriteLock)
                {
                    // Re-enable or shared full-clear did not complete cleanly -> keep startup write restrictions locked for this session.
                    canSaveOnly = false;
                    canUpdateHomepage = false;
                    canOpenApply = false;
                }
                else if (sit == OperationalSituation.ManagedUnifiedValid)
                {
                    canSaveOnly = true;
                    canUpdateHomepage = true;
                    canOpenApply = true;
                }
                else if (sit == OperationalSituation.FreshBlankForFirstApply)
                {
                    canSaveOnly = false;
                    canUpdateHomepage = false;
                    canOpenApply = true; // Apply dialog will allow D only when source is valid
                }
                else if (sit == OperationalSituation.ProtectedOrUnavailable)
                {
                    bool isManagedNonUnified =
                        _lastAccessQuery != null &&
                        _lastAccessQuery.Ok &&
                        _lastAccessQuery.CleanupSucceeded &&
                        !_lastAccessQuery.OutcomeIndeterminate &&
                        _lastAccessQuery.State == AssignedAccessState.ManagedByKioskSetup &&
                        !KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, GetLiveStartUriFromQuery(_lastAccessQuery));
                    bool rootIsEmpty;
                    bool rootHasAny;
                    string rootErr;
                    LauncherManager.InspectKioskDirectoryContent(_kioskDirectory, out rootIsEmpty, out rootHasAny, out rootErr);
                    canOpenApply = isManagedNonUnified && string.IsNullOrEmpty(rootErr) &&
                        ((_lastSettingsLoad != null && _lastSettingsLoad.IsValid) || rootIsEmpty);
                    canSaveOnly = false;
                    canUpdateHomepage = false;
                }
                else
                {
                    // Blocking startup / corrupted / preserved states: block all normal writes!
                    canSaveOnly = false;
                    canUpdateHomepage = false;
                    canOpenApply = false;
                }
            }

            btnSaveOnly.Enabled = canSaveOnly;
            btnUpdateHomepage.Enabled = canUpdateHomepage;
            btnApplyUnified.Enabled = canOpenApply;

            UpdateRemoveButtonState();
        }

        private void UpdateRemoveButtonState()
        {
            bool canRemove =
                !_isBusy &&
                _isAdmin &&
                _lastAccessQuery != null &&
                _lastAccessQuery.Ok &&
                _lastAccessQuery.State == AssignedAccessState.ManagedByKioskSetup;

            btnRemoveKiosk.Enabled = canRemove;
            if (canRemove)
            {
                btnRemoveKiosk.BackColor = ColDangerBg;
                btnRemoveKiosk.ForeColor = ColDanger;
                btnRemoveKiosk.FlatAppearance.BorderColor = ColDangerBorder;
                toolTip.SetToolTip(btnRemoveKiosk, "解除本工具設定的圖書館專用模式");
            }
            else
            {
                btnRemoveKiosk.BackColor = ColSubtleBg;
                btnRemoveKiosk.ForeColor = ColMuted;
                btnRemoveKiosk.FlatAppearance.BorderColor = ColBorder;
                string reason;
                if (_isBusy) reason = "目前正在執行其他操作";
                else if (!_isAdmin) reason = "需以系統管理員權限執行才能解除";
                else if (_lastAccessQuery == null || !_lastAccessQuery.Ok) reason = "尚未確認目前系統狀態";
                else if (_lastAccessQuery.State == AssignedAccessState.ExternalKiosk) reason = "偵測到外部專用模式，本工具不自動解除";
                else reason = "目前尚未啟用圖書館專用模式";
                toolTip.SetToolTip(btnRemoveKiosk, reason);
            }
        }

        private void UpdateOverviewQuickSummaries()
        {
            if (_settings == null || _isBusy) return;
            string uiMode = GetSelectedHomepageModeFromUi();
            KioskSettings candidate = BuildCandidateSettingsSnapshot();
            bool hasValidPersisted = _lastSettingsLoad != null && _lastSettingsLoad.IsValid;
            List<string> effectiveConfirmed = GetEffectiveConfirmedRulesForUiMode(uiMode);

            if (KioskSettings.IsWebsiteMode(uiMode))
            {
                if (_pendingWebsiteSource != null)
                {
                    lblQuickHomepageSummary.Text = string.Format("完整本地網站・已選來源待更新（{0} 檔）", _pendingWebsiteSource.FileCount);
                }
                else if (hasValidPersisted &&
                         KioskSettings.IsWebsiteMode(_persistedHomepageMode) &&
                         LauncherManager.HasValidWebsiteEntry(_kioskDirectory))
                {
                    lblQuickHomepageSummary.Text = "完整本地網站・website\\index.html 已就緒";
                }
                else
                {
                    lblQuickHomepageSummary.Text = "完整本地網站・尚未匯入來源";
                }
            }
            else if (KioskSettings.IsCustomHtmlMode(uiMode))
            {
                if (!string.IsNullOrWhiteSpace(_pendingCustomHtmlPath))
                {
                    lblQuickHomepageSummary.Text = string.Format("自訂網頁・已選新檔待更新（{0} 條候選規則）", effectiveConfirmed.Count);
                }
                else if (hasValidPersisted &&
                         KioskSettings.IsCustomHtmlMode(_persistedHomepageMode) &&
                         LauncherManager.HasValidWebsiteEntry(_kioskDirectory))
                {
                    lblQuickHomepageSummary.Text = string.Format("自訂網頁・website\\index.html 已就緒（{0} 條規則）", effectiveConfirmed.Count);
                }
                else
                {
                    lblQuickHomepageSummary.Text = "自訂網頁・尚未選擇網頁檔";
                }
            }
            else
            {
                lblQuickHomepageSummary.Text = string.Format("內建範本・{0} 個網站按鈕", candidate.Entries.Count);
            }

            WhitelistSummary wl = WhitelistManager.BuildSummary(_kioskDirectory, candidate);
            lblQuickWhitelistSummary.Text = string.Format("候選自動 {0} 筆 ＋ 手動 {1} 筆（共 {2} 筆）",
                wl.DerivedRules.Count, wl.ManualRules.Count, wl.Count);

            int idle = (int)numIdleMinutes.Value;
            string idleStr = idle > 0 ? (idle + " 分鐘重設") : "關閉閒置重設";
            string scaleStr = FormatScaleDisplay(IndexToScalePercent(cboEdgeScale.SelectedIndex));
            lblQuickSettingsSummary.Text = idleStr + "・" + scaleStr;
        }

        // =====================================================================
        // Live Windows Native Status Query
        // =====================================================================
        private void RefreshLiveStatusAsync()
        {
            RefreshLiveStatusAsync(false);
        }

        private void RefreshLiveStatusAsync(bool preserveLatestStatus)
        {
            if (_isBusy) return;

            string preservedText = lblLatestStatus.Text;
            Color preservedColor = lblLatestStatusDot.ForeColor;

            try
            {
                _lastPreflightCheck = KioskEdgePolicy.CheckMachineUrlBlocklist();
            }
            catch
            {
                _lastPreflightCheck = null;
            }

            if (!_isAdmin)
            {
                _lastAccessQuery = null;
                _lastGpoSnapshot = null;
                _lastGpoError = null;
                ApplyNonAdminStatusToUi();
                UpdateRemoveButtonState();
                if (!preserveLatestStatus)
                {
                    UpdateLatestStatus("一般權限模式（未查詢系統狀態）", ColWarn);
                }
                return;
            }

            SetBusy(true, "正在檢查電腦狀態，請稍候……");
            AppendLog("開始透過 Windows 原生介面檢查目前 Kiosk 狀態...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskAccessResult aa = null;
                EdgePolicySnapshot gpo = null;
                string gpoError = null;
                MachineUrlBlocklistCheckResult preflight = null;

                try
                {
                    preflight = KioskEdgePolicy.CheckMachineUrlBlocklist();
                }
                catch
                {
                    preflight = null;
                }

                try
                {
                    aa = KioskAccess.Query();
                    if (aa.Ok && aa.State == AssignedAccessState.ManagedByKioskSetup && !string.IsNullOrWhiteSpace(aa.KioskSid))
                    {
                        try
                        {
                            gpo = KioskEdgePolicy.ReadPolicies(aa.KioskSid);
                        }
                        catch (Exception ex)
                        {
                            gpoError = ex.Message;
                        }
                    }
                }
                catch (Exception ex)
                {
                    aa = new KioskAccessResult();
                    aa.Ok = false;
                    aa.Error = ex.Message;
                    aa.CleanupSucceeded = false;
                }

                SafeUiInvoke(delegate
                {
                    _lastPreflightCheck = preflight;
                    ApplyLiveStatusToUi(aa, gpo, gpoError);
                    bool queryOk = aa != null && aa.Ok;
                    if (!queryOk)
                    {
                        string failText = "電腦狀態檢查失敗。";
                        if (preserveLatestStatus && !string.IsNullOrWhiteSpace(preservedText))
                        {
                            string baseText = preservedText.Trim().TrimEnd('。', '；');
                            string combined = baseText + "；" + failText;
                            Size textArea = new Size(Math.Max(1, lblLatestStatus.Width - lblLatestStatus.Padding.Horizontal), 0);
                            int maxH = Math.Max(1, lblLatestStatus.Height - lblLatestStatus.Padding.Vertical);
                            if (TextRenderer.MeasureText(combined, lblLatestStatus.Font, textArea, TextFormatFlags.WordBreak).Height > maxH)
                            {
                                string compact = baseText + "；狀態檢查失敗。";
                                if (TextRenderer.MeasureText(compact, lblLatestStatus.Font, textArea, TextFormatFlags.WordBreak).Height <= maxH)
                                {
                                    combined = compact;
                                }
                                else if (string.Equals(baseText, "設定檔無效或損壞，請依提示清除重設", StringComparison.Ordinal))
                                {
                                    combined = "設定檔損壞；狀態檢查失敗。";
                                }
                                else
                                {
                                    combined = compact;
                                }
                            }
                            failText = combined;
                        }
                        SetBusy(false, failText, ColDanger);
                    }
                    else if (preserveLatestStatus)
                    {
                        SetBusy(false, preservedText, preservedColor);
                    }
                    else
                    {
                        bool needsAttention = !aa.CleanupSucceeded || aa.OutcomeIndeterminate || aa.State == AssignedAccessState.ExternalKiosk;
                        if (aa.State == AssignedAccessState.ManagedByKioskSetup)
                        {
                            string liveStartUri = GetLiveStartUriFromQuery(aa);
                            string liveRequiredRule = GetLiveRequiredAllowlistRuleFromQuery(aa);
                            string forbiddenLocalRule = GetForbiddenLocalAllowlistRuleForPersistedMode();
                            if (string.IsNullOrWhiteSpace(aa.KioskSid) ||
                                string.IsNullOrWhiteSpace(liveStartUri) ||
                                !KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, liveStartUri) ||
                                string.IsNullOrWhiteSpace(liveRequiredRule) ||
                                !string.IsNullOrEmpty(gpoError) ||
                                gpo == null ||
                                GetMissingRequiredPolicies(gpo, liveRequiredRule, forbiddenLocalRule).Count > 0)
                            {
                                needsAttention = true;
                            }
                        }
                        SetBusy(
                            false,
                            needsAttention ? "電腦狀態檢查完成（需檢核）。" : "電腦狀態檢查完成。",
                            needsAttention ? ColWarn : ColSuccess);
                    }

                    EvaluateStartupGateOnceIfNeeded();
                });
            });
        }

        private void ApplyNonAdminStatusToUi()
        {
            SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                "目前為一般權限（尚未檢查系統狀態）",
                "需管理員權限",
                "目前尚未以系統管理員身分執行。您可先編輯設定，或點選「以管理員重啟」檢查與套用。");
            lblMetricName.Text = "-";
            lblMetricIdle.Text = "-";
            lblMetricScale.Text = "-";
            lblMetricWhitelist.Text = "-";
        }

        internal static List<string> GetMissingRequiredPolicies(EdgePolicySnapshot gpo, string requiredHomepageUri)
        {
            return GetMissingRequiredPolicies(gpo, requiredHomepageUri, null);
        }

        internal static List<string> GetMissingRequiredPolicies(
            EdgePolicySnapshot gpo,
            string requiredHomepageUri,
            string forbiddenLocalRule)
        {
            List<string> missing = new List<string>();
            if (gpo == null)
            {
                missing.Add("未讀取瀏覽器政策");
                return missing;
            }

            if (!gpo.HasKioskAddressBarEditingEnabled || gpo.KioskAddressBarEditingEnabled != 0)
            {
                missing.Add("網址列唯讀 (KioskAddressBarEditingEnabled=0)");
            }

            bool hasBlockAll = false;
            if (gpo.UrlBlocklist != null)
            {
                for (int i = 0; i < gpo.UrlBlocklist.Count; i++)
                {
                    if (string.Equals((gpo.UrlBlocklist[i].Value ?? string.Empty).Trim(), "*", StringComparison.Ordinal))
                    {
                        hasBlockAll = true;
                        break;
                    }
                }
            }
            if (!hasBlockAll)
            {
                missing.Add("全站預設封鎖 (URLBlocklist=*)");
            }

            if (string.IsNullOrWhiteSpace(requiredHomepageUri))
            {
                missing.Add("無法確認必要本機白名單（啟動入口不符或已儲存模式未知）");
            }
            else
            {
                bool hasHomepageAllow = false;
                List<string> extraFileRules = new List<string>();
                if (gpo.UrlAllowlist != null)
                {
                    for (int i = 0; i < gpo.UrlAllowlist.Count; i++)
                    {
                        string val = (gpo.UrlAllowlist[i].Value ?? string.Empty).Trim();
                        if (string.Equals(val, requiredHomepageUri, StringComparison.Ordinal))
                        {
                            hasHomepageAllow = true;
                            continue;
                        }
                        if ((!string.IsNullOrWhiteSpace(forbiddenLocalRule) &&
                             string.Equals(val, forbiddenLocalRule, StringComparison.Ordinal)) ||
                            val.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!extraFileRules.Contains(val))
                            {
                                extraFileRules.Add(val);
                            }
                        }
                    }
                }
                if (!hasHomepageAllow)
                {
                    missing.Add("缺少必要本機白名單 (" + requiredHomepageUri + ")");
                }
                if (extraFileRules.Count > 0)
                {
                    missing.Add("存在非必要的本機 file: 授權 (" + string.Join("、", extraFileRules.ToArray()) + ")");
                }
            }

            return missing;
        }

        internal void ApplyLiveStatusToUi(KioskAccessResult aa, EdgePolicySnapshot gpo, string gpoError)
        {
            _lastAccessQuery = aa;
            _lastGpoSnapshot = gpo;
            _lastGpoError = gpoError;
            LoadEnvironmentInfo();

            if (aa == null || !aa.Ok)
            {
                string err = aa == null ? "未知錯誤" : (aa.Error ?? "未知錯誤");
                SetStatusVisual("✕", ColDanger, ColDangerBg, ColDangerBorder,
                    "無法檢查目前專用模式狀態",
                    "檢查失敗",
                    "檢查失敗：" + err + "（可於左下「操作紀錄」或「系統診斷」查看詳細原因。）");
                lblMetricName.Text = "-";
                lblMetricIdle.Text = "-";
                lblMetricScale.Text = "-";
                lblMetricWhitelist.Text = "-";
                AppendLog("Assigned Access 查詢失敗：" + err);
                UpdateActionEligibilityUi();
                return;
            }

            if (!aa.CleanupSucceeded)
            {
                AppendLog("警告：查詢暫存排程清除失敗：" + (aa.CleanupError ?? "未知錯誤"));
            }

            if (aa.State == AssignedAccessState.None)
            {
                bool rootEmpty;
                bool rootHasAny;
                string rootInspectErr;
                LauncherManager.InspectKioskDirectoryContent(_kioskDirectory, out rootEmpty, out rootHasAny, out rootInspectErr);
                bool hasValidSaved = _lastSettingsLoad != null && _lastSettingsLoad.IsValid;
                string noneDesc = (!hasValidSaved && rootEmpty && string.IsNullOrEmpty(rootInspectErr))
                    ? "這台電腦目前為一般登入模式且 Kiosk 資料夾為空白。調整好首頁、白名單與畫面設定後，按右下角「套用設定」執行「D. 完整套用所有設定」即可啟用。"
                    : "這台電腦目前未啟用專用模式，但資料夾保留既有設定或舊資料。請依啟動選擇視窗處理，或關閉重開後選擇依原設定重新啟用／清除資料重新設定。";
                SetStatusVisual("i", ColWarn, ColWarnBg, ColWarnBorder,
                    "尚未啟用圖書館專用模式",
                    "一般模式",
                    noneDesc);
                lblMetricName.Text = "未啟用";
                lblMetricIdle.Text = "-";
                lblMetricScale.Text = "-";
                lblMetricWhitelist.Text = "-";
                AppendLog("查詢結果：目前未啟用圖書館專用模式（None）。");
            }
            else if (aa.State == AssignedAccessState.ExternalKiosk)
            {
                string legacyNote = string.IsNullOrWhiteSpace(aa.LegacyKioskModeApp)
                    ? string.Empty
                    : ("（舊式設定：" + aa.LegacyKioskModeApp + "）");
                SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                    "偵測到其他方式建立的專用模式",
                    "外部設定",
                    "此電腦已有其他工具設定的專用模式" + legacyNote + "；本工具不會自動覆蓋或解除，請先依原方式解除。");
                lblMetricName.Text = aa.DisplayName ?? "外部設定";
                lblMetricIdle.Text = "-";
                lblMetricScale.Text = "-";
                lblMetricWhitelist.Text = "未讀取";
                AppendLog("查詢結果：偵測到外部或舊式 Kiosk（ExternalKiosk）" + legacyNote + "。");
            }
            else
            {
                string edgeArgs = KioskAccess.ExtractEdgeArgumentsFromXml(aa.ConfigurationXml);
                string liveStartUri = KioskAccess.ExtractKioskStartUrlFromArguments(edgeArgs);
                int? idle = KioskAccess.ExtractIdleTimeoutFromArguments(edgeArgs);
                int scale = KioskAccess.ExtractEdgeScalePercentFromArguments(edgeArgs);
                bool matchesUnified = KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, liveStartUri);

                string requiredRule = KioskAccess.DeriveRequiredAllowlistRuleForStartUri(
                    _kioskDirectory, liveStartUri, _persistedHomepageMode);
                string forbiddenLocalRule = GetForbiddenLocalAllowlistRuleForPersistedMode();
                List<string> missingPolicies = (string.IsNullOrEmpty(gpoError) && gpo != null)
                    ? GetMissingRequiredPolicies(gpo, requiredRule, forbiddenLocalRule)
                    : null;

                lblMetricName.Text = string.IsNullOrWhiteSpace(aa.DisplayName) ? "-" : aa.DisplayName;
                lblMetricIdle.Text = idle.HasValue ? (idle.Value > 0 ? (idle.Value + " 分鐘") : "已關閉") : "-";
                lblMetricScale.Text = FormatScaleDisplay(scale);
                if (!string.IsNullOrEmpty(gpoError))
                {
                    lblMetricWhitelist.Text = "讀取失敗";
                }
                else if (gpo != null)
                {
                    lblMetricWhitelist.Text = (missingPolicies != null && missingPolicies.Count > 0)
                        ? (gpo.UrlAllowlist.Count + " 筆（需檢核）")
                        : (gpo.UrlAllowlist.Count + " 筆");
                }
                else
                {
                    lblMetricWhitelist.Text = "未確認";
                }

                if (aa.OutcomeIndeterminate)
                {
                    SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                        "專用模式狀態結果不確定",
                        "需檢核",
                        "系統回報 Assigned Access 查詢結果不確定，請檢視左下「系統診斷」或重新檢查狀態，必要時重新完整套用。");
                    AppendLog("查詢結果：Assigned Access 回報 OutcomeIndeterminate=True（需檢核）。");
                }
                else if (string.IsNullOrWhiteSpace(aa.KioskSid))
                {
                    SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                        "已找到專用模式設定，但無法確認帳號",
                        "需檢核",
                        "已找到本工具的專用模式設定，但無法確認目標帳號，未讀取白名單政策。請查看左下「系統診斷」。");
                    AppendLog("查詢結果：已找到專用模式設定（ManagedByKioskSetup），但無法確認目標 SID。");
                }
                else if (!string.IsNullOrEmpty(gpoError))
                {
                    SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                        "已設定專用模式，瀏覽器政策讀取失敗",
                        "需檢核",
                        "已偵測到專用模式設定，但讀取目標帳號的瀏覽器政策時發生錯誤：" + gpoError);
                    AppendLog(string.Format("查詢結果：已設定專用模式（SID={0}），但瀏覽器政策讀取失敗：{1}", aa.KioskSid, gpoError));
                }
                else if (gpo == null)
                {
                    SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                        "已設定專用模式，瀏覽器政策需檢查",
                        "需檢核",
                        "已偵測到專用模式設定，但尚未取得目標帳號的瀏覽器政策快照。請查看左下「系統診斷」或重新套用設定。");
                    AppendLog(string.Format("查詢結果：已設定專用模式（SID={0}），但未取得瀏覽器政策快照。", aa.KioskSid));
                }
                else if (string.IsNullOrWhiteSpace(liveStartUri) || !matchesUnified)
                {
                    SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                        "已設定專用模式，啟動入口不符合本版統一入口",
                        "需檢核",
                        "目前 Assigned Access 的啟動入口為「" + (string.IsNullOrWhiteSpace(liveStartUri) ? "無法解析" : liveStartUri) +
                        "」，與本版統一入口不符。本工具不自動遷移舊入口，請先依原流程解除後再重新套用，或查看左下「系統診斷」。");
                    AppendLog("查詢結果：已找到專用模式設定，但啟動入口不符合本版統一入口（需檢核）。");
                }
                else if (_lastSettingsLoad == null || !_lastSettingsLoad.IsValid)
                {
                    bool rootEmpty;
                    bool rootHasAny;
                    string rootInspectErr;
                    LauncherManager.InspectKioskDirectoryContent(_kioskDirectory, out rootEmpty, out rootHasAny, out rootInspectErr);
                    if (rootEmpty && string.IsNullOrEmpty(rootInspectErr))
                    {
                        SetStatusVisual("i", ColWarn, ColWarnBg, ColWarnBorder,
                            "已設定專用模式，資料夾已清空待重新設定",
                            "待套用 D",
                            "目前專用模式仍啟用中，且正式 Kiosk 資料夾已清空（尚無 settings.json）。請直接準備首頁來源與白名單，再點選右下角「套用設定 → D. 完整套用所有設定」，無須再次清除。");
                        AppendLog("查詢結果：專用模式已啟用且正式根已空白，等待教師直接準備來源並執行 D 完整套用。");
                    }
                    else
                    {
                        SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                            "已設定專用模式，但設定檔遺失或損壞",
                            "需檢核",
                            "無法確認已儲存的首頁模式（settings.json 遺失或無效），因此無法核對必要本機白名單。請先備份並清除資料後重新開啟並完整套用，或使用右側「解除專用模式」。");
                        AppendLog("查詢結果：專用模式已啟用，但 settings.json 遺失或損壞，無法確認必要本機規則（需檢核）。");
                    }
                }
                else if (missingPolicies != null && missingPolicies.Count > 0)
                {
                    string missingText = string.Join("、", missingPolicies.ToArray());
                    SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                        "已設定專用模式，瀏覽器政策需檢查",
                        "需檢核",
                        "已偵測到專用模式設定，但目標帳號的瀏覽器政策檢查發現異常：" + missingText + "。請更新白名單或查看左下「系統診斷」。");
                    AppendLog(string.Format("查詢結果：已設定專用模式（帳號={0}，SID={1}），但瀏覽器政策需檢核：{2}。",
                        aa.KioskAccount ?? "?", aa.KioskSid, missingText));
                }
                else
                {
                    SetStatusVisual("✓", ColSuccess, ColSuccessBg, ColSuccessBorder,
                        "已偵測到專用模式及必要瀏覽器政策",
                        "已確認",
                        string.Format("已儲存模式：{0}；已確認 Assigned Access 統一入口及必要瀏覽器政策。實際自動登入與網站限制請於重新開機後確認。",
                            GetHomepageModeDisplayName(_persistedHomepageMode)));
                    AppendLog(string.Format("查詢結果：已確認 Assigned Access 及必要政策（ManagedByKioskSetup），模式={0}，帳號={1}，SID={2}。",
                        _persistedHomepageMode, aa.KioskAccount ?? "?", aa.KioskSid));
                }
            }

            UpdateActionEligibilityUi();
        }

        private void SetStatusVisual(
            string iconText,
            Color fg,
            Color bg,
            Color border,
            string headline,
            string pillText,
            string desc)
        {
            lblStatusIcon.Text = iconText;
            lblStatusIcon.ForeColor = fg;
            lblStatusIcon.BackColor = bg;
            SetBoxBorderColor(lblStatusIcon, border);

            lblStatusHeadline.Text = headline;
            lblStatusPill.Text = pillText;
            lblStatusPill.ForeColor = fg;
            lblStatusPill.BackColor = bg;
            SetBoxBorderColor(lblStatusPill, border);

            lblStatusDesc.Text = desc;
        }

        // =====================================================================
        // Startup Gate (Evaluated ONCE after initial live AA query), Re-enable & Full Clear
        // =====================================================================
        private void EvaluateStartupGateOnceIfNeeded()
        {
            if (_startupGateEvaluated || !_isAdmin)
            {
                return;
            }
            if (_lastAccessQuery == null)
            {
                return;
            }

            _startupGateEvaluated = true;
            OperationalSituation sit = EvaluateOperationalSituation();
            if (sit != OperationalSituation.UnenabledValidPreservedWithEntry &&
                sit != OperationalSituation.UnenabledValidPreservedMissingEntry &&
                sit != OperationalSituation.UnenabledInvalidWithOldData &&
                sit != OperationalSituation.ManagedUnifiedInvalidWithOldData)
            {
                return;
            }

            while (!this.IsDisposed)
            {
                int action = ShowStartupGateDialog(sit);
                if (action == 1 && sit == OperationalSituation.UnenabledValidPreservedWithEntry)
                {
                    ExecuteReenableFromPreservedSettings();
                    return;
                }
                if (action == 2)
                {
                    bool started = StartOfficialFullClearWorkflow(sit == OperationalSituation.ManagedUnifiedInvalidWithOldData);
                    if (started)
                    {
                        return;
                    }
                    // Teacher cancelled confirmation -> stay in startup gate dialog rather than dropping into editing.
                    continue;
                }
                if (action == 3 && sit == OperationalSituation.ManagedUnifiedInvalidWithOldData)
                {
                    StartRemoveWorkflow();
                    return;
                }

                // action == 0 (Cancel & Exit, or closed modal window)
                AppendLog("教師於啟動選擇視窗選擇取消並離開程式。");
                _suppressClosingBlock = true;
                this.Close();
                return;
            }
        }

        /// <summary>
        /// Returns: 1 = Re-enable, 2 = Full Clear, 3 = Existing Remove (only for ManagedUnifiedInvalidWithOldData), 0 = Cancel & Exit.
        /// </summary>
        private int ShowStartupGateDialog(OperationalSituation sit)
        {
            bool canReenable = (sit == OperationalSituation.UnenabledValidPreservedWithEntry);
            bool canDirectRemove = (sit == OperationalSituation.ManagedUnifiedInvalidWithOldData);

            string title;
            string bodyText;
            if (sit == OperationalSituation.UnenabledValidPreservedWithEntry)
            {
                title = "偵測到先前保留的 Kiosk 設定";
                bodyText = string.Format(
                    "已儲存首頁模式：{0}\r\n" +
                    "實際資料目錄：{1}\r\n\r\n" +
                    "將使用最後儲存的設定重新啟用專用模式，並保留目前的首頁及網站檔案。\r\n" +
                    "（注意：已儲存設定可能與先前實際生效政策略有差異，重新啟用後可再透過正常首頁與白名單更新調整。）\r\n\r\n" +
                    "操作提醒：進行 Kiosk 設定、更新或解除前，強烈建議先完整登出 Kiosk 帳號，而非僅切換使用者。",
                    GetHomepageModeDisplayName(_persistedHomepageMode),
                    _kioskDirectory);
            }
            else if (sit == OperationalSituation.UnenabledValidPreservedMissingEntry)
            {
                title = "偵測到保留設定但找不到首頁入口";
                bodyText = string.Format(
                    "已儲存首頁模式：{0}\r\n" +
                    "實際資料目錄：{1}\r\n\r\n" +
                    "目前未啟用專用模式，但正式首頁入口 website\\index.html 不存在或無法安全使用，因此無法直接依原設定重新啟用。\r\n" +
                    "您可先離開程式、自行補回首頁檔案後重開，或自行備份後選擇「清除資料，重新設定」。",
                    GetHomepageModeDisplayName(_persistedHomepageMode),
                    _kioskDirectory);
            }
            else if (sit == OperationalSituation.ManagedUnifiedInvalidWithOldData)
            {
                title = "設定檔遺失或損壞（專用模式仍啟用中）";
                bodyText = string.Format(
                    "實際資料目錄：{0}\r\n" +
                    "設定檔異常原因：{1}\r\n\r\n" +
                    "目前 Windows 專用模式仍受本工具管理，但 settings.json 遺失或無效且資料夾仍有舊資料，無法進行一般編輯或局部更新。\r\n\r\n" +
                    "建議處理方式：\r\n" +
                    "1. 先自行備份資料夾內所需檔案，並保持 Kiosk 帳號完整登出。\r\n" +
                    "2. 點選「清除資料，重新設定」清空資料夾（保留根目錄，不撤回 AA／GPO／捷徑），程式關閉後重新開啟並執行「完整套用所有設定 (D)」。\r\n" +
                    "   （從清除前至完整套用成功前，請勿中途登入 Kiosk 或重新開機。）\r\n" +
                    "3. 若您原本只想結束專用模式，也可直接點選「解除專用模式」。",
                    _kioskDirectory,
                    (_lastSettingsLoad != null && !string.IsNullOrEmpty(_lastSettingsLoad.Error)) ? _lastSettingsLoad.Error : "找不到有效的 settings.json");
            }
            else
            {
                title = "Kiosk 資料夾設定異常或存在舊資料";
                bodyText = string.Format(
                    "實際資料目錄：{0}\r\n" +
                    "設定檔狀態：{1}\r\n\r\n" +
                    "目前未啟用專用模式，但資料夾內找不到可信的有效 settings.json 且仍有舊資料，已停用一般編輯與套用。\r\n" +
                    "請先自行備份所需檔案後選擇「清除資料，重新設定」，或取消離開程式手動清理後重開。",
                    _kioskDirectory,
                    (_lastSettingsLoad != null && !string.IsNullOrEmpty(_lastSettingsLoad.Error)) ? _lastSettingsLoad.Error : "settings.json 不存在");
            }

            int chosen = 0;
            using (Form dlg = CreateBaseModal(title, 780, canDirectRemove ? 470 : 410))
            {
                Panel pnlFoot = new Panel();
                pnlFoot.Dock = DockStyle.Bottom;
                pnlFoot.Height = 62;
                pnlFoot.BackColor = ColSubtleBg;
                pnlFoot.Padding = new Padding(20, 11, 20, 11);
                AddTopBorder(pnlFoot, ColBorder);

                FlowLayoutPanel flpBtns = new FlowLayoutPanel();
                flpBtns.Dock = DockStyle.Right;
                flpBtns.AutoSize = true;
                flpBtns.WrapContents = false;
                flpBtns.FlowDirection = FlowDirection.RightToLeft;

                Button btnCancelExit = MakeSecondaryButton("取消並離開程式", 150, 40);
                btnCancelExit.Margin = new Padding(10, 0, 0, 0);
                btnCancelExit.Click += delegate { chosen = 0; dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };
                flpBtns.Controls.Add(btnCancelExit);

                if (canDirectRemove)
                {
                    Button btnRemove = MakeSecondaryButton("解除專用模式", 136, 40);
                    btnRemove.ForeColor = ColDanger;
                    btnRemove.Margin = new Padding(10, 0, 0, 0);
                    btnRemove.Click += delegate { chosen = 3; dlg.DialogResult = DialogResult.OK; dlg.Close(); };
                    flpBtns.Controls.Add(btnRemove);
                }

                Button btnClearAll = new Button();
                btnClearAll.Text = "清除資料，重新設定";
                btnClearAll.Size = new Size(172, 40);
                btnClearAll.Margin = new Padding(10, 0, 0, 0);
                btnClearAll.BackColor = ColDanger;
                btnClearAll.ForeColor = Color.White;
                btnClearAll.FlatStyle = FlatStyle.Flat;
                btnClearAll.FlatAppearance.BorderSize = 0;
                btnClearAll.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
                btnClearAll.Cursor = Cursors.Hand;
                btnClearAll.Click += delegate { chosen = 2; dlg.DialogResult = DialogResult.OK; dlg.Close(); };
                flpBtns.Controls.Add(btnClearAll);

                if (canReenable)
                {
                    Button btnReenable = MakePrimaryButton("依原設定重新啟用", 168, 40);
                    btnReenable.Margin = new Padding(0);
                    btnReenable.Click += delegate { chosen = 1; dlg.DialogResult = DialogResult.OK; dlg.Close(); };
                    flpBtns.Controls.Add(btnReenable);
                }

                pnlFoot.Controls.Add(flpBtns);

                Panel pnlBody = new Panel();
                pnlBody.Dock = DockStyle.Fill;
                pnlBody.AutoScroll = true;
                pnlBody.Padding = new Padding(24, 20, 24, 16);

                Label lblBody = new Label();
                lblBody.Dock = DockStyle.Top;
                lblBody.AutoSize = true;
                lblBody.MaximumSize = new Size(Math.Max(360, dlg.ClientSize.Width - 68), 0);
                lblBody.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
                lblBody.ForeColor = ColText;
                lblBody.Text = bodyText;
                pnlBody.Controls.Add(lblBody);

                dlg.Controls.Add(pnlBody);
                dlg.Controls.Add(pnlFoot);
                dlg.CancelButton = btnCancelExit;
                dlg.ShowDialog(this);
            }
            return chosen;
        }

        private bool ConfirmOfficialFullClearOnUi(bool aaStillManaged)
        {
            string officialDir = KioskAccess.GetDefaultKioskDirectory();
            using (Form dlg = CreateBaseModal("確認清除 Kiosk 資料夾內所有資料", 740, aaStillManaged ? 420 : 360))
            {
                Panel pnlFoot = new Panel();
                pnlFoot.Dock = DockStyle.Bottom;
                pnlFoot.Height = 62;
                pnlFoot.BackColor = ColSubtleBg;
                pnlFoot.Padding = new Padding(22, 11, 22, 11);
                AddTopBorder(pnlFoot, ColBorder);

                Button btnConfirm = new Button();
                btnConfirm.Text = "確認全部清除";
                btnConfirm.Size = new Size(146, 40);
                btnConfirm.Dock = DockStyle.Right;
                btnConfirm.DialogResult = DialogResult.OK;
                btnConfirm.BackColor = ColDanger;
                btnConfirm.ForeColor = Color.White;
                btnConfirm.FlatStyle = FlatStyle.Flat;
                btnConfirm.FlatAppearance.BorderSize = 0;
                btnConfirm.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
                btnConfirm.Cursor = Cursors.Hand;

                Panel gap = new Panel { Dock = DockStyle.Right, Width = 12 };
                Button btnCancel = MakeSecondaryButton("取消", 104, 40);
                btnCancel.DialogResult = DialogResult.Cancel;
                btnCancel.Dock = DockStyle.Right;

                pnlFoot.Controls.Add(btnCancel);
                pnlFoot.Controls.Add(gap);
                pnlFoot.Controls.Add(btnConfirm);

                Panel pnlBody = new Panel();
                pnlBody.Dock = DockStyle.Fill;
                pnlBody.AutoScroll = true;
                pnlBody.Padding = new Padding(24, 20, 24, 16);

                Label lblMsg = new Label();
                lblMsg.Dock = DockStyle.Top;
                lblMsg.AutoSize = true;
                lblMsg.MaximumSize = new Size(Math.Max(360, dlg.ClientSize.Width - 68), 0);
                lblMsg.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
                lblMsg.ForeColor = ColText;
                lblMsg.Text =
                    "即將清空以下正式 Kiosk 資料夾內的所有內容（保留根目錄本身）：\r\n" +
                    officialDir + "\r\n\r\n" +
                    "• 將刪除目錄內所有檔案與子資料夾（包含 website、settings.json 及教師自行放置的檔案）。\r\n" +
                    "• 請先自行完成備份，本工具不提供自動備份或復原。\r\n" +
                    "• 不會刪除根目錄以外的檔案，亦不異動管理員桌面捷徑、Assigned Access、GPO 或帳號。" +
                    (aaStillManaged
                        ? "\r\n\r\n重要提醒（專用模式仍啟用中）：\r\n從清除前直到重新開啟本工具並完成「完整套用所有設定 (D)」成功為止，請保持 Kiosk 帳號完整登出，切勿中途登入 Kiosk 或重新開機。"
                        : string.Empty);

                pnlBody.Controls.Add(lblMsg);
                dlg.Controls.Add(pnlBody);
                dlg.Controls.Add(pnlFoot);
                dlg.CancelButton = btnCancel;
                dlg.ActiveControl = btnCancel;
                return dlg.ShowDialog(this) == DialogResult.OK;
            }
        }

        private bool StartOfficialFullClearWorkflow(bool aaStillManaged)
        {
            if (_isBusy) return false;
            if (!_isAdmin)
            {
                PromptNeedAdmin();
                return false;
            }
            if (!ConfirmOfficialFullClearOnUi(aaStillManaged))
            {
                AppendLog("教師已取消清除正式 Kiosk 資料夾。");
                return false;
            }

            SetBusy(true, "正在清除正式 Kiosk 資料夾內所有資料，請稍候……");
            AppendLog("=== 開始共用「清除資料，重新設定」（僅清空正式 Kiosk 根目錄內容）===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskFullClearResult res;
                try
                {
                    res = KioskWorkflow.ClearOfficialKioskDirectoryContents(
                        delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); });
                }
                catch (Exception ex)
                {
                    res = new KioskFullClearResult();
                    res.Ok = false;
                    res.TargetDirectory = KioskAccess.GetDefaultKioskDirectory();
                    res.FailedStage = "清除目錄內容";
                    res.Error = ex.Message;
                }

                SafeUiInvoke(delegate
                {
                    if (res.Ok)
                    {
                        SetBusy(false, "資料清除完成，即將關閉程式。", ColSuccess);
                        AppendLog("正式 Kiosk 資料夾內容已清空：" + res.TargetDirectory);
                        string doneMsg =
                            "已清空正式 Kiosk 資料夾內所有內容（保留根目錄本身）：\n" +
                            res.TargetDirectory + "\n\n" +
                            "本次未異動 Assigned Access、GPO、帳號或管理員桌面捷徑。\n" +
                            (aaStillManaged
                                ? "提醒：在重新開啟本工具並完成「完整套用所有設定 (D)」前，請保持 Kiosk 完整登出，勿中途登入 Kiosk 或重新開機。\n\n"
                                : string.Empty) +
                            "按下確定後將關閉程式，請重新開啟 KioskSetup 進行全新設定。";
                        MessageBox.Show(this, doneMsg, "清除完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        _suppressClosingBlock = true;
                        this.Close();
                        return;
                    }

                    // Lock normal writes BEFORE SetBusy(false) so eligibility recalculation and later refreshes cannot unlock D!
                    _sessionWriteLock = true;
                    SetBusy(false, "資料清除失敗：" + (res.FailedStage ?? "錯誤"), ColDanger);
                    string failDetail = string.Format(
                        "失敗階段：{0}\n原因：{1}\n\n（本次工作階段已維持停用一般編輯與寫入；您仍可檢視「系統診斷」或執行「解除專用模式」。請先排除問題後關閉程式並重新開啟，再依實際狀態繼續操作。）",
                        res.FailedStage ?? "-",
                        res.Error ?? "未知錯誤");
                    AppendLog("正式 Kiosk 資料夾清除失敗：" + failDetail.Replace("\n", " "));
                    MessageBox.Show(this, failDetail, "資料清除未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    UpdateActionEligibilityUi();
                });
            });

            return true;
        }

        private void ExecuteReenableFromPreservedSettings()
        {
            if (_isBusy) return;
            if (!_isAdmin)
            {
                PromptNeedAdmin();
                return;
            }
            if (_persistedSettingsSnapshot == null || _lastSettingsLoad == null || !_lastSettingsLoad.IsValid)
            {
                MessageBox.Show(this, "找不到有效的已儲存設定檔，無法依原設定重新啟用。", "無法重新啟用",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!LauncherManager.HasValidWebsiteEntry(_kioskDirectory))
            {
                MessageBox.Show(this, "找不到有效的既有首頁入口 website\\index.html，無法依原設定重新啟用（不自動生成或置換）。",
                    "首頁入口缺失", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Use persisted settings snapshot directly — NEVER call ReadControlsIntoSettings().
            KioskSettings preserved = _persistedSettingsSnapshot.Clone();
            string preservedMode = _lastSettingsLoad.PersistedHomepageMode;
            preserved.HomepageMode = preservedMode;

            WhitelistSummary wlSummary = WhitelistManager.BuildSummary(_kioskDirectory, preserved);
            if (wlSummary.ExceedsLimit || wlSummary.HasInvalidRules)
            {
                _sessionWriteLock = true;
                AppendLog("依原設定重新啟用被拒：已儲存白名單規則不合規：" + wlSummary.ValidationError);
                MessageBox.Show(
                    this,
                    "已儲存的設定檔包含不合規的白名單規則，無法直接套用至系統政策：\n\n" +
                    wlSummary.ValidationError + "\n\n" +
                    "請關閉程式後自行修正 settings.json 再重新開啟，或重新開啟後於啟動選擇視窗選擇「清除資料，重新設定」。",
                    "已儲存白名單規則無效",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                UpdateActionEligibilityUi();
                return;
            }

            if (!_winInfo.IsSupported)
            {
                DialogResult cont = MessageBox.Show(
                    this,
                    _winInfo.SupportNote + "\n\n是否仍要繼續嘗試依原設定重新啟用？",
                    "系統版本提醒",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (cont != DialogResult.Yes)
                {
                    UpdateActionEligibilityUi();
                    return;
                }
            }

            KioskApplyOptions options = new KioskApplyOptions();
            options.KioskDirectory = _kioskDirectory;
            options.Settings = preserved;
            options.FinalAllowlist = wlSummary.ExternalMergedRules;
            options.PreserveExistingHomepage = true;
            options.OverwriteHomepage = false;
            options.ReplaceWholeWebsite = false;
            options.PendingWebsiteSource = null;
            options.PendingCustomHtmlPath = null;
            options.UrlBlocklistPrompt = PromptMachineUrlBlocklist;
            options.Log = delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); };

            SetBusy(true, "正在依原設定重新啟用專用模式，請稍候……");
            AppendLog("=== 開始依原設定重新啟用圖書館專用模式（保留既有 website 與 index.html）===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskApplyResult res;
                try
                {
                    res = KioskWorkflow.ApplyKiosk(options);
                }
                catch (Exception ex)
                {
                    res = new KioskApplyResult();
                    res.Ok = false;
                    res.FailedStage = "依原設定重新啟用";
                    res.Error = ex.Message;
                }
                SafeUiInvoke(delegate
                {
                    HandleFullApplyResultOnUi(res, preserved, preservedMode, true);
                });
            });
        }

        // =====================================================================
        // Unified Bottom Actions: Save Settings Only & Apply Settings
        // =====================================================================
        private void SaveSettingsOnlyWithFeedback()
        {
            if (_isBusy) return;
            if (!_isAdmin)
            {
                AppendLog("僅儲存設定需先以系統管理員身分確認目前專用模式狀態，已停止寫入。");
                UpdateLatestStatus("僅儲存設定需要系統管理員權限", ColWarn);
                PromptNeedAdmin();
                return;
            }

            OperationalSituation sit = EvaluateOperationalSituation();
            if (_sessionWriteLock || sit != OperationalSituation.ManagedUnifiedValid)
            {
                MessageBox.Show(
                    this,
                    "目前狀態不可使用「僅儲存設定」（首次啟用、空白重設、保留設定選擇、啟動作業未完成或設定異常均不可透過僅儲存建立或覆寫設定檔）。",
                    "目前無法僅儲存設定",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            KioskSettings candidate = BuildCandidateSettingsSnapshot();
            if (HasUnappliedHomepageSwitchOrImport())
            {
                AppendLog("首頁來源尚未更新（存在未套用的模式切換、待匯入來源或缺少來源），未寫入 settings.json。");
                UpdateLatestStatus("首頁來源尚未更新，請先執行更新首頁", ColWarn);
                MessageBox.Show(
                    this,
                    "首頁來源尚未更新，請先執行「更新首頁」或「套用設定」。\n\n（為避免設定檔與實際首頁或系統狀態不一致，目前不會僅儲存此候選設定。）",
                    "尚有未更新的首頁來源",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            try
            {
                KioskWorkflow.SaveSettingsOnly(_kioskDirectory, candidate, _isAdmin);
                CommitAppliedSettingsState();
                RefreshCommittedUiAfterIdle();
                AppendLog("已儲存設定檔 (settings.json)，尚未套用至 Windows 系統。");
                UpdateLatestStatus("已儲存設定檔（尚未套用）", ColPrimary);
                MessageBox.Show(
                    this,
                    "設定檔已儲存至：\n" + _settingsPath + "\n\n此操作僅保存設定檔，尚未寫入首頁檔案或套用至 Windows。\n若要讓變更生效，請點選右下角「套用設定」。",
                    "已儲存設定檔",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (UnauthorizedAccessException ex)
            {
                AppendLog("儲存設定檔失敗（權限不足）：" + ex.Message);
                UpdateLatestStatus("儲存設定檔失敗（權限不足）", ColDanger);
                if (!_isAdmin)
                {
                    PromptNeedAdmin();
                }
                else
                {
                    MessageBox.Show(this, "儲存設定檔失敗（目錄權限不足）：\n" + ex.Message, "儲存失敗",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                AppendLog("儲存設定檔失敗：" + ex.Message);
                UpdateLatestStatus("儲存設定檔失敗", ColDanger);
                MessageBox.Show(this, "儲存設定檔失敗：\n" + ex.Message, "儲存失敗",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void StartUnifiedApplyWorkflow()
        {
            if (_isBusy) return;
            if (!_isAdmin)
            {
                PromptNeedAdmin();
                return;
            }

            OperationalSituation sit = EvaluateOperationalSituation();
            if (_lastAccessQuery != null && _lastAccessQuery.State == AssignedAccessState.ExternalKiosk)
            {
                MessageBox.Show(
                    this,
                    "偵測到外部或舊式專用模式設定，本工具不會自動覆蓋或接管。\n請先依原方式解除後，再重新檢查狀態與套用。",
                    "無法套用（外部設定）",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            if (_sessionWriteLock || IsBlockingSituation(sit))
            {
                MessageBox.Show(
                    this,
                    _sessionWriteLock
                        ? "先前的啟動作業（依原設定重新啟用或清除資料）未完整成功，本次工作階段已鎖定一般編輯與寫入。請查看「系統診斷」或排除問題後關閉程式並重新開啟。"
                        : "目前狀態尚未完成啟動選擇或清除異常資料，無法執行一般套用。",
                    "目前無法套用",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            KioskSettings candidate = BuildCandidateSettingsSnapshot();
            WhitelistSummary wlSummary = WhitelistManager.BuildSummary(_kioskDirectory, candidate);

            ApplyScopeChoice choice;
            if (!ShowApplyConfirmDialog(sit, candidate, wlSummary, out choice))
            {
                AppendLog("教師已取消本次套用。");
                return;
            }

            if (choice == ApplyScopeChoice.FullApply && !_winInfo.IsSupported)
            {
                DialogResult cont = MessageBox.Show(
                    this,
                    _winInfo.SupportNote + "\n\n是否仍要繼續嘗試套用？",
                    "系統版本提醒",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (cont != DialogResult.Yes) return;
            }

            if (choice == ApplyScopeChoice.HomepageOnly)
            {
                ExecuteHomepageOnlyUpdate(candidate);
            }
            else if (choice == ApplyScopeChoice.WhitelistOnly)
            {
                ExecuteWhitelistOnlyUpdate(candidate, wlSummary);
            }
            else if (choice == ApplyScopeChoice.HomepageAndWhitelist)
            {
                ExecuteHomepageThenWhitelistUpdate(candidate, wlSummary);
            }
            else
            {
                ExecuteFullApply(candidate, wlSummary);
            }
        }

        private bool CheckHomepagePrerequisitesBeforeUpdate(out string errorMessage)
        {
            return HasValidSourceForCurrentMode(out errorMessage);
        }

        private bool ConfirmHomepageReplacementOnUi(bool isOperationC, bool isOperationD)
        {
            if (!IsModeSwitchOrNewSource())
            {
                return true;
            }
            string websiteDir = KioskAccess.GetWebsiteDirectory(_kioskDirectory);
            if (!Directory.Exists(websiteDir))
            {
                return true;
            }

            string scopeNote = isOperationC
                ? "\r\n\r\n本次將執行「C. 更新首頁與白名單」，會同時更新首頁及系統白名單（不重寫 Assigned Access）。"
                : (isOperationD ? "\r\n\r\n本次將依您的選擇執行「D. 完整套用所有設定」，會一併寫入 Assigned Access、首頁、白名單與瀏覽器設定。" : string.Empty);

            using (Form dlg = CreateBaseModal("確認更換首頁", 680, 310))
            {
                Panel pnlFoot = new Panel();
                pnlFoot.Dock = DockStyle.Bottom;
                pnlFoot.Height = 62;
                pnlFoot.BackColor = ColSubtleBg;
                pnlFoot.Padding = new Padding(22, 11, 22, 11);
                AddTopBorder(pnlFoot, ColBorder);

                Button btnConfirm = new Button();
                btnConfirm.Text = "確認清除並更新";
                btnConfirm.Size = new Size(156, 40);
                btnConfirm.Dock = DockStyle.Right;
                btnConfirm.DialogResult = DialogResult.OK;
                btnConfirm.BackColor = ColDanger;
                btnConfirm.ForeColor = Color.White;
                btnConfirm.FlatStyle = FlatStyle.Flat;
                btnConfirm.FlatAppearance.BorderSize = 0;
                btnConfirm.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
                btnConfirm.Cursor = Cursors.Hand;

                Panel gap = new Panel { Dock = DockStyle.Right, Width = 12 };
                Button btnCancel = MakeSecondaryButton("取消", 104, 40);
                btnCancel.DialogResult = DialogResult.Cancel;
                btnCancel.Dock = DockStyle.Right;

                pnlFoot.Controls.Add(btnCancel);
                pnlFoot.Controls.Add(gap);
                pnlFoot.Controls.Add(btnConfirm);

                Panel pnlBody = new Panel();
                pnlBody.Dock = DockStyle.Fill;
                pnlBody.AutoScroll = true;
                pnlBody.Padding = new Padding(24, 20, 24, 16);

                Label lblMsg = new Label();
                lblMsg.Dock = DockStyle.Top;
                lblMsg.AutoSize = true;
                lblMsg.MaximumSize = new Size(Math.Max(360, dlg.ClientSize.Width - 68), 0);
                lblMsg.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
                lblMsg.ForeColor = ColText;
                lblMsg.Text =
                    "原有網站內容將全部刪除，包含網頁、圖片、PDF、影片及其他檔案。請確認已完成備份。" +
                    scopeNote;
                pnlBody.Controls.Add(lblMsg);

                dlg.Controls.Add(pnlBody);
                dlg.Controls.Add(pnlFoot);
                dlg.CancelButton = btnCancel;
                dlg.ActiveControl = btnCancel;
                return dlg.ShowDialog(this) == DialogResult.OK;
            }
        }

        private bool InvokeConfirmOnUi(Func<bool> confirmAction)
        {
            bool confirmed = false;
            Action run = delegate { confirmed = confirmAction(); };
            if (this.InvokeRequired) this.Invoke(run);
            else run();
            return confirmed;
        }

        private void UpdateBusyMessageSafe(string busyText)
        {
            SafeUiInvoke(delegate
            {
                if (_isBusy && !string.IsNullOrWhiteSpace(busyText))
                {
                    lblFooterHint.Text = busyText;
                    UpdateLatestStatus(busyText, ColPrimary);
                }
            });
        }

        private void UpdateHomepageFromDesignPage()
        {
            if (_isBusy) return;
            if (!_isAdmin)
            {
                AppendLog("更新首頁需查詢系統狀態並寫入受保護資料夾，請以系統管理員身分執行。");
                UpdateLatestStatus("更新首頁需要系統管理員權限", ColWarn);
                PromptNeedAdmin();
                return;
            }

            OperationalSituation sit = EvaluateOperationalSituation();
            if (_sessionWriteLock || sit != OperationalSituation.ManagedUnifiedValid)
            {
                string msg;
                if (_sessionWriteLock)
                {
                    msg = "先前的啟動作業（依原設定重新啟用或清除資料）未完整成功，本次工作階段已鎖定一般編輯與寫入。請查看「系統診斷」或排除問題後關閉程式並重新開啟。";
                }
                else if (sit == OperationalSituation.FreshBlankForFirstApply)
                {
                    msg = "目前尚未完成首次啟用（或剛清空資料夾）。請先於右下角點選「套用設定」，執行「D. 完整套用所有設定」。";
                }
                else
                {
                    msg = "目前系統狀態不符合已管理且統一入口之條件（例如外部專用模式、舊入口、狀態查詢失敗或設定檔異常），已停止更新首頁。";
                }
                MessageBox.Show(this, msg, "目前無法更新首頁", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string prereqErr;
            if (!CheckHomepagePrerequisitesBeforeUpdate(out prereqErr))
            {
                MessageBox.Show(this, prereqErr, "尚未準備首頁來源", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Reuse identical candidate whitelist validation for BOTH A (same mode) and C (switch/re-import).
            KioskSettings candidate = BuildCandidateSettingsSnapshot();
            WhitelistSummary wlSummary = WhitelistManager.BuildSummary(_kioskDirectory, candidate);
            if (wlSummary.ExceedsLimit || wlSummary.HasInvalidRules)
            {
                MessageBox.Show(
                    this,
                    wlSummary.ValidationError,
                    wlSummary.ExceedsLimit ? "超過白名單上限" : "白名單規則無效",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            if (IsModeSwitchOrNewSource())
            {
                ExecuteHomepageThenWhitelistUpdate(candidate, wlSummary);
            }
            else
            {
                ExecuteHomepageOnlyUpdate(candidate);
            }
        }

        private void ExecuteHomepageOnlyUpdate(KioskSettings candidate)
        {
            if (_isBusy) return;
            if (IsModeSwitchOrNewSource())
            {
                MessageBox.Show(
                    this,
                    "切換首頁模式或重新匯入來源時，必須一併更新白名單，不可執行「只更新首頁」。請選擇「更新首頁與白名單 (C)」或「完整套用所有設定 (D)」。",
                    "不可只更新首頁",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            string prereqErr;
            if (!CheckHomepagePrerequisitesBeforeUpdate(out prereqErr))
            {
                MessageBox.Show(this, prereqErr, "尚未準備首頁來源", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            WhitelistSummary wlCheck = WhitelistManager.BuildSummary(_kioskDirectory, candidate);
            if (wlCheck.ExceedsLimit || wlCheck.HasInvalidRules)
            {
                MessageBox.Show(
                    this,
                    wlCheck.ValidationError,
                    wlCheck.ExceedsLimit ? "超過白名單上限" : "白名單規則無效",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true, "正在檢查目前狀態並更新首頁，請稍候……");
            AppendLog("=== 開始只更新首頁 (A)（不動系統白名單與 Assigned Access）===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskAccessResult aa;
                try
                {
                    aa = KioskAccess.Query();
                }
                catch (Exception ex)
                {
                    aa = new KioskAccessResult();
                    aa.Ok = false;
                    aa.Error = ex.Message;
                    aa.CleanupSucceeded = false;
                }

                if (!aa.Ok || !aa.CleanupSucceeded)
                {
                    string err = !aa.Ok ? (aa.Error ?? "查詢 Assigned Access 失敗。") : ("暫存排程清除失敗：" + (aa.CleanupError ?? "未知錯誤"));
                    SafeUiInvoke(delegate
                    {
                        SetBusy(false, "首頁更新未完成（狀態查詢失敗）", ColDanger);
                        AppendLog("查詢系統狀態失敗，已停止更新首頁：" + err);
                        MessageBox.Show(this, "無法確認目前專用模式狀態，已停止更新首頁：\n" + err, "狀態查詢失敗",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                    return;
                }

                if (aa.State != AssignedAccessState.ManagedByKioskSetup)
                {
                    string reason = aa.State == AssignedAccessState.ExternalKiosk
                        ? "偵測到外部或舊式專用模式設定，拒絕更新首頁。"
                        : "目前尚未啟用本工具管理的專用模式，請使用「完整套用所有設定 (D)」。";
                    SafeUiInvoke(delegate
                    {
                        SetBusy(false, "首頁更新已停止", ColWarn);
                        AppendLog(reason);
                        MessageBox.Show(this, reason, "無法更新首頁", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                    return;
                }

                string liveStartUri = GetLiveStartUriFromQuery(aa);
                if (!KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, liveStartUri))
                {
                    SafeUiInvoke(delegate
                    {
                        SetBusy(false, "啟動入口不符合統一入口，已停止更新", ColWarn);
                        AppendLog("目前 Assigned Access 啟動入口不符合本版統一入口，已停止只更新首頁。");
                        MessageBox.Show(
                            this,
                            "目前啟用的啟動入口不符合本版統一入口（website\\index.html），已停止更新首頁。\n請先依原流程解除後再重新套用，或查看左下「系統診斷」。",
                            "啟動入口不符",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    });
                    return;
                }

                UpdateBusyMessageSafe("正在更新首頁與設定檔，請稍候……");
                HomepageSaveResult saveRes;
                try
                {
                    saveRes = KioskWorkflow.SaveHomepageAndSettingsOnly(
                        _kioskDirectory, candidate, true, null, null, false, aa);
                }
                catch (Exception ex)
                {
                    saveRes = new HomepageSaveResult();
                    saveRes.Ok = false;
                    saveRes.FailedStage = "更新首頁";
                    saveRes.Error = ex.Message;
                }

                SafeUiInvoke(delegate
                {
                    if (!saveRes.Ok)
                    {
                        if (saveRes.HomepageUpdated && !saveRes.SettingsSaved)
                        {
                            string partialDetail = BuildHomepageSavePartialFailureDetail(saveRes, false);
                            AppendLog("首頁檔案已更新，但設定檔儲存失敗：" + (saveRes.Error ?? "未知錯誤"));
                            SetBusy(false, "首頁已更新，但設定檔儲存失敗", ColDanger);
                            RefreshCommittedUiAfterIdle();
                            MessageBox.Show(this, partialDetail, "首頁已更新，設定檔未儲存",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            RefreshLiveStatusAsync(true);
                        }
                        else
                        {
                            AppendLog("更新首頁失敗：" + (saveRes.Error ?? "未知錯誤"));
                            SetBusy(false, "首頁更新失敗", ColDanger);
                            MessageBox.Show(this, "更新首頁失敗：\n" + (saveRes.Error ?? "未知錯誤"), "更新未完成",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                        return;
                    }

                    CommitAppliedSettingsState();
                    bool isTemplateA = KioskSettings.IsTemplateMode(candidate.HomepageMode);
                    string msg = isTemplateA
                        ? "首頁及設定檔已更新，本次未修改系統白名單。若有新增、移除或變更允許網站，請更新白名單。"
                        : "首頁更新或確認已完成（既有首頁入口已確認，設定檔已更新），本次未修改系統白名單。若有新增、移除或變更允許網站，請更新白名單。";
                    string shortStatus = isTemplateA
                        ? "首頁及設定檔已更新（未改白名單）。"
                        : "首頁更新或確認已完成（未改白名單）。";
                    string doneTitle = isTemplateA ? "首頁更新完成" : "首頁更新或確認已完成";
                    SetBusy(false, shortStatus);
                    RefreshCommittedUiAfterIdle();
                    AppendLog(msg);
                    MessageBox.Show(this, msg, doneTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    RefreshLiveStatusAsync(true);
                });
            });
        }

        private void ExecuteWhitelistOnlyUpdate(KioskSettings candidate, WhitelistSummary summary)
        {
            if (HasUnappliedHomepageSwitchOrImport())
            {
                AppendLog("尚有未完成的首頁模式切換或待匯入來源，拒絕單獨執行「只更新白名單」。");
                UpdateLatestStatus("首頁來源尚未更新，請先執行更新首頁", ColWarn);
                MessageBox.Show(
                    this,
                    "首頁來源尚未更新（存在未完成的首頁模式切換、尚未匯入首頁或待套用來源）。\n\n為避免白名單與實際首頁不一致，請改選「更新首頁與白名單 (C)」或「完整套用所有設定 (D)」。",
                    "無法只更新白名單",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            if (summary.ExceedsLimit || summary.HasInvalidRules)
            {
                MessageBox.Show(this, summary.ValidationError,
                    summary.ExceedsLimit ? "超過白名單上限" : "白名單規則無效",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true, "正在更新白名單政策，請稍候……");
            AppendLog("=== 開始只更新白名單 (B)（不動首頁與 Assigned Access）===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskUpdateWhitelistResult res;
                try
                {
                    res = KioskWorkflow.UpdateWhitelistOnly(
                        _kioskDirectory,
                        candidate,
                        delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); },
                        false);
                }
                catch (Exception ex)
                {
                    res = new KioskUpdateWhitelistResult();
                    res.Ok = false;
                    res.FailedStage = "更新白名單";
                    res.Error = ex.Message;
                }

                SafeUiInvoke(delegate
                {
                    if (res.Ok)
                    {
                        CommitAppliedSettingsState();
                    }
                    SetBusy(false, res.Ok ? "白名單已更新。" : "白名單更新失敗", res.Ok ? ColSuccess : ColDanger);
                    if (res.Ok)
                    {
                        RefreshCommittedUiAfterIdle();
                    }
                    if (!res.Ok)
                    {
                        string stageSummary = BuildPartialWhitelistStageSummary(res, false);
                        string detail = string.Format("失敗階段：{0}\n原因：{1}{2}",
                            res.FailedStage ?? "-",
                            res.Error ?? "未知錯誤",
                            string.IsNullOrEmpty(stageSummary) ? string.Empty : ("\n\n" + stageSummary));
                        AppendLog("白名單更新失敗：" + detail.Replace("\n", " "));
                        MessageBox.Show(this, detail, "更新未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        DialogResult reboot = MessageBox.Show(
                            this,
                            string.Format(
                                "已更新允許網站白名單（共 {0} 筆），本次未重寫 Assigned Access，亦未套用「瀏覽器及畫面設定」中的其他變更。\n\n建議重新開機一次讓專用模式套用最新白名單。\n是否立即重新啟動？",
                                res.PolicySnapshot == null ? summary.Count : res.PolicySnapshot.UrlAllowlist.Count),
                            "白名單更新完成",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Information,
                            MessageBoxDefaultButton.Button2);
                        if (reboot == DialogResult.Yes)
                        {
                            KioskWorkflow.RestartComputer();
                        }
                    }
                    RefreshLiveStatusAsync(!res.Ok);
                });
            });
        }

        private void ExecuteHomepageThenWhitelistUpdate(KioskSettings candidate, WhitelistSummary summary)
        {
            string prereqErr;
            if (!CheckHomepagePrerequisitesBeforeUpdate(out prereqErr))
            {
                MessageBox.Show(this, prereqErr, "尚未準備首頁來源", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (summary.ExceedsLimit || summary.HasInvalidRules)
            {
                MessageBox.Show(this, summary.ValidationError,
                    summary.ExceedsLimit ? "超過白名單上限" : "白名單規則無效",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            WebsiteImportValidation pendingWeb = KioskSettings.IsWebsiteMode(candidate.HomepageMode) ? _pendingWebsiteSource : null;
            string pendingCustom = KioskSettings.IsCustomHtmlMode(candidate.HomepageMode) ? _pendingCustomHtmlPath : null;
            string previousPersistedMode = _persistedHomepageMode;
            string desiredMode = KioskSettings.NormalizeHomepageMode(candidate.HomepageMode);

            SetBusy(true, "正在檢查目前專用模式狀態，請稍候……");
            AppendLog("=== 開始更新首頁與白名單 (C)（不重寫 Assigned Access）===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskAccessResult aa;
                try
                {
                    aa = KioskAccess.Query();
                }
                catch (Exception ex)
                {
                    aa = new KioskAccessResult();
                    aa.Ok = false;
                    aa.Error = ex.Message;
                    aa.CleanupSucceeded = false;
                }

                if (!aa.Ok || !aa.CleanupSucceeded)
                {
                    string err = !aa.Ok ? (aa.Error ?? "查詢 Assigned Access 失敗。") : ("暫存排程清除失敗：" + (aa.CleanupError ?? "未知錯誤"));
                    SafeUiInvoke(delegate
                    {
                        SetBusy(false, "更新未完成（狀態查詢失敗）", ColDanger);
                        AppendLog("查詢系統狀態失敗，尚未寫入任何檔案：" + err);
                        MessageBox.Show(this, "無法確認目前專用模式狀態，已停止更新：\n" + err, "狀態查詢失敗",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                    return;
                }

                if (aa.State != AssignedAccessState.ManagedByKioskSetup)
                {
                    SafeUiInvoke(delegate
                    {
                        string reason = aa.State == AssignedAccessState.ExternalKiosk
                            ? "偵測到外部專用模式，拒絕更新。"
                            : "目前尚未啟用專用模式，請使用「完整套用所有設定 (D)」。";
                        SetBusy(false, "更新已停止", ColWarn);
                        AppendLog(reason);
                        MessageBox.Show(this, reason, "無法更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                    return;
                }

                string liveStartUri = GetLiveStartUriFromQuery(aa);
                if (!KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, liveStartUri))
                {
                    SafeUiInvoke(delegate
                    {
                        SetBusy(false, "啟動入口不符合統一入口，已停止更新", ColWarn);
                        AppendLog("目前 Assigned Access 啟動入口不符合本版統一入口，已停止首頁與白名單更新（不自動重寫 AA）。");
                        MessageBox.Show(
                            this,
                            "目前啟用的啟動入口不符合本版統一入口（website\\index.html），尚未寫入任何檔案。\n請先依原流程解除後再重新套用，或查看左下「系統診斷」。",
                            "啟動入口不符",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    });
                    return;
                }

                bool replaceConfirmed = InvokeConfirmOnUi(delegate
                {
                    return ConfirmHomepageReplacementOnUi(true, false);
                });
                if (!replaceConfirmed)
                {
                    SafeUiInvoke(delegate
                    {
                        AppendLog("教師已取消更新首頁與白名單。");
                        SetBusy(false, "已取消更新", ColWarn);
                    });
                    return;
                }

                // Stage 1: Homepage replacement/update + settings.json save (do NOT drop busy before Stage 2!)
                UpdateBusyMessageSafe("步驟 1/2：正在更新首頁與設定檔，請稍候……");
                HomepageSaveResult stage1Res;
                try
                {
                    stage1Res = KioskWorkflow.SaveHomepageAndSettingsOnly(
                        _kioskDirectory, candidate, true, pendingWeb, pendingCustom, true, aa);
                }
                catch (Exception ex)
                {
                    stage1Res = new HomepageSaveResult();
                    stage1Res.Ok = false;
                    stage1Res.FailedStage = "更新首頁";
                    stage1Res.Error = ex.Message;
                }

                if (!stage1Res.Ok)
                {
                    SafeUiInvoke(delegate
                    {
                        if (stage1Res.HomepageUpdated && !stage1Res.SettingsSaved)
                        {
                            string partialDetail = BuildHomepageSavePartialFailureDetail(stage1Res, true);
                            SetBusy(false, "首頁已更新，但設定檔儲存失敗（GPO 未執行）", ColDanger);
                            RefreshCommittedUiAfterIdle();
                            AppendLog("步驟 1 部分失敗（首頁已更新、settings.json 儲存失敗、後續 GPO 未執行）：" + (stage1Res.Error ?? "未知錯誤"));
                            MessageBox.Show(this, partialDetail, "首頁已更新，設定檔未儲存",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            RefreshLiveStatusAsync(true);
                        }
                        else
                        {
                            SetBusy(false, "首頁更新失敗", ColDanger);
                            AppendLog("步驟 1（更新首頁）失敗，已停止更新白名單：" + (stage1Res.Error ?? "未知錯誤"));
                            MessageBox.Show(
                                this,
                                "步驟 1（更新首頁與設定檔）失敗，尚未寫入系統白名單：\n" + (stage1Res.Error ?? "未知錯誤"),
                                "更新未完成",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Error);
                        }
                    });
                    return;
                }
                SafeUiInvoke(delegate { AppendLog("  步驟 1 完成：已更新首頁與設定檔 (settings.json)。"); });

                // Stage 2: GPO whitelist update (does NOT depend on UI BeginInvoke clearing pending; skips redundant JSON save!)
                UpdateBusyMessageSafe("步驟 2/2：正在更新系統白名單政策，請稍候……");
                KioskUpdateWhitelistResult wlRes;
                try
                {
                    wlRes = KioskWorkflow.UpdateWhitelistOnly(
                        _kioskDirectory,
                        candidate,
                        delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); },
                        true);
                }
                catch (Exception ex)
                {
                    wlRes = new KioskUpdateWhitelistResult();
                    wlRes.Ok = false;
                    wlRes.SettingsSaved = true;
                    wlRes.FailedStage = "更新白名單";
                    wlRes.Error = ex.Message;
                }

                SafeUiInvoke(delegate
                {
                    // Stage 1 succeeded -> ALWAYS commit state first, then drop busy, THEN refresh UI summaries!
                    CommitAppliedSettingsState();

                    if (!wlRes.Ok)
                    {
                        string statusMsg;
                        string dialogTitle;
                        string detail = BuildOperationCStage2FailureMessage(
                            wlRes, previousPersistedMode, desiredMode, out statusMsg, out dialogTitle);
                        SetBusy(false, statusMsg, ColDanger);
                        RefreshCommittedUiAfterIdle();
                        AppendLog("步驟 2（更新白名單）失敗（步驟 1 首頁與設定檔已完成）：" + statusMsg + " — " + (wlRes.Error ?? "未知錯誤"));
                        MessageBox.Show(this, detail, dialogTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        bool sameModeNonTemplate =
                            !KioskSettings.IsTemplateMode(desiredMode) &&
                            pendingWeb == null &&
                            string.IsNullOrWhiteSpace(pendingCustom) &&
                            string.Equals(previousPersistedMode, desiredMode, StringComparison.OrdinalIgnoreCase);
                        SetBusy(
                            false,
                            sameModeNonTemplate ? "首頁更新或確認與白名單已完成。" : "首頁與白名單已更新。",
                            ColSuccess);
                        RefreshCommittedUiAfterIdle();
                        string cDoneMsg = sameModeNonTemplate
                            ? string.Format(
                                "首頁更新或確認已完成，並已依序更新設定檔與允許網站白名單（共 {0} 筆），本次未重寫 Assigned Access，亦未套用「瀏覽器及畫面設定」中的其他變更。\n\n建議重新開機一次確認最新設定生效。\n是否立即重新啟動？",
                                wlRes.PolicySnapshot == null ? summary.Count : wlRes.PolicySnapshot.UrlAllowlist.Count)
                            : string.Format(
                                "已依序更新首頁、設定檔與允許網站白名單（共 {0} 筆），本次未重寫 Assigned Access，亦未套用「瀏覽器及畫面設定」中的其他變更。\n\n建議重新開機一次確認最新設定生效。\n是否立即重新啟動？",
                                wlRes.PolicySnapshot == null ? summary.Count : wlRes.PolicySnapshot.UrlAllowlist.Count);
                        DialogResult reboot = MessageBox.Show(
                            this,
                            cDoneMsg,
                            "更新完成",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Information,
                            MessageBoxDefaultButton.Button2);
                        if (reboot == DialogResult.Yes)
                        {
                            KioskWorkflow.RestartComputer();
                        }
                    }
                    RefreshLiveStatusAsync(!wlRes.Ok);
                });
            });
        }

        internal static string BuildHomepageSavePartialFailureDetail(HomepageSaveResult saveRes, bool hasFollowingGpoStage)
        {
            string pendingStages = hasFollowingGpoStage
                ? "設定檔 settings.json 儲存、使用者 GPO 寫入、GPO 讀回驗證、gpupdate /force"
                : "設定檔 settings.json 儲存";
            string gpoNote = hasFollowingGpoStage
                ? "後續系統白名單 GPO 尚未執行（不自動回滾）。"
                : "本次未修改系統白名單（不自動回滾）。";
            return string.Format(
                "首頁檔案已更新，但設定檔 settings.json 儲存失敗；{0}\n\n" +
                "失敗階段：{1}\n原因：{2}\n\n" +
                "已完成階段：首頁檔案更新\n" +
                "未完成階段：{3}",
                gpoNote,
                saveRes == null ? "儲存設定檔" : (saveRes.FailedStage ?? "儲存設定檔"),
                saveRes == null ? "未知錯誤" : (saveRes.Error ?? "未知錯誤"),
                pendingStages);
        }

        internal static string BuildOperationCStage2FailureMessage(
            KioskUpdateWhitelistResult wlRes,
            string previousPersistedMode,
            string desiredMode,
            out string statusText,
            out string dialogTitle)
        {
            string stageSummary = BuildPartialWhitelistStageSummary(wlRes, true);
            bool prevWasWebsite = !string.IsNullOrEmpty(previousPersistedMode) && KioskSettings.IsWebsiteMode(previousPersistedMode);
            bool nowIsWebsite = KioskSettings.IsWebsiteMode(desiredMode);
            string transitionNote = string.Empty;

            string headline;
            if (wlRes != null && wlRes.GpoWriteSucceeded && wlRes.GpoReadBackVerified && !wlRes.GpUpdateSucceeded)
            {
                statusText = "首頁與 GPO 已更新，但 gpupdate 失敗";
                dialogTitle = "首頁與 GPO 已寫入，但 gpupdate 失敗";
                headline = "步驟 1（首頁與設定檔 settings.json）及使用者 GPO 寫入與讀回驗證皆已完成，但 gpupdate /force 失敗（無法保證 Edge 已實際套用，不自動回滾）：";
            }
            else if (wlRes != null && wlRes.GpoWriteSucceeded && !wlRes.GpoReadBackVerified)
            {
                statusText = "首頁已更新，但 GPO 讀回未確認";
                dialogTitle = "首頁已更新，GPO 讀回未確認";
                headline = "步驟 1（首頁與設定檔 settings.json）已完成，步驟 2 使用者 GPO 已寫入，但讀回驗證未確認（尚未確認 Edge 實際生效，不自動回滾）：";
            }
            else
            {
                statusText = "首頁已更新，但白名單 GPO 寫入失敗";
                dialogTitle = "首頁已更新，白名單 GPO 寫入未確認完成";
                headline = "首頁及設定檔已更新完成，但使用者 GPO 寫入未確認完成，實際政策內容尚待確認。本工具不自動回滾。";
            }

            if (!prevWasWebsite && nowIsWebsite)
            {
                transitionNote = "\n注意：由單一首頁切換為完整本地網站時，因白名單政策未確認完成，網站子頁可能仍受阻擋。";
            }
            else if (prevWasWebsite && !nowIsWebsite)
            {
                transitionNote = "\n注意：由完整本地網站切回單一首頁時，因白名單政策未確認完成，原網站目錄授權 (website/) 可能仍然存在。";
            }

            return string.Format(
                "{0}\n\n" +
                "失敗階段：{1}\n原因：{2}{3}{4}\n\n" +
                "您可直接點選右下角「套用設定 → B. 只更新白名單」重新執行 GPO 與原則更新。",
                headline,
                wlRes == null ? "-" : (wlRes.FailedStage ?? "-"),
                wlRes == null ? "未知錯誤" : (wlRes.Error ?? "未知錯誤"),
                string.IsNullOrEmpty(stageSummary) ? string.Empty : ("\n\n" + stageSummary),
                transitionNote);
        }

        private void ExecuteFullApply(KioskSettings candidate, WhitelistSummary wlSummary)
        {
            string prereqErr;
            if (!CheckHomepagePrerequisitesBeforeUpdate(out prereqErr))
            {
                MessageBox.Show(this, prereqErr, "尚未準備首頁來源", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (wlSummary.ExceedsLimit || wlSummary.HasInvalidRules)
            {
                MessageBox.Show(this, wlSummary.ValidationError,
                    wlSummary.ExceedsLimit ? "超過白名單上限" : "白名單規則無效",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!ConfirmHomepageReplacementOnUi(false, true))
            {
                AppendLog("教師已取消完整套用。");
                return;
            }

            string desiredMode = KioskSettings.NormalizeHomepageMode(candidate.HomepageMode);
            WebsiteImportValidation pendingWeb = KioskSettings.IsWebsiteMode(desiredMode) ? _pendingWebsiteSource : null;
            string pendingCustom = KioskSettings.IsCustomHtmlMode(desiredMode) ? _pendingCustomHtmlPath : null;

            KioskApplyOptions options = new KioskApplyOptions();
            options.KioskDirectory = _kioskDirectory;
            options.Settings = candidate;
            options.FinalAllowlist = wlSummary.ExternalMergedRules;
            options.PreserveExistingHomepage = false;
            options.OverwriteHomepage = KioskSettings.IsTemplateMode(desiredMode);
            options.ReplaceWholeWebsite = IsModeSwitchOrNewSource();
            options.PendingWebsiteSource = pendingWeb;
            options.PendingCustomHtmlPath = pendingCustom;
            options.UrlBlocklistPrompt = PromptMachineUrlBlocklist;
            options.Log = delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); };

            SetBusy(true, "正在套用設定，請稍候……");
            AppendLog("=== 開始完整套用所有設定 (D) ===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskApplyResult res;
                try
                {
                    res = KioskWorkflow.ApplyKiosk(options);
                }
                catch (Exception ex)
                {
                    res = new KioskApplyResult();
                    res.Ok = false;
                    res.FailedStage = "套用設定";
                    res.Error = ex.Message;
                }
                SafeUiInvoke(delegate
                {
                    HandleFullApplyResultOnUi(res, candidate, desiredMode, false);
                });
            });
        }

        private void CommitAppliedSettingsState()
        {
            _pendingWebsiteSource = null;
            _pendingWebsiteConfirmedRules = null;
            _pendingCustomHtmlPath = null;
            _pendingCustomConfirmedRules = null;
            _lastSettingsLoad = KioskSettings.LoadWithStatus(_settingsPath);
            if (_lastSettingsLoad.IsValid)
            {
                _persistedHomepageMode = _lastSettingsLoad.PersistedHomepageMode;
                _persistedSettingsSnapshot = _lastSettingsLoad.Settings.Clone();
                _settings = _lastSettingsLoad.Settings.Clone();
            }
            else
            {
                // Do NOT treat a failed re-read as a valid persisted mode!
                _persistedHomepageMode = null;
                _persistedSettingsSnapshot = null;
                AppendLog("警告：操作後重新讀取 settings.json 失敗或內容無效（不視為有效已儲存模式）：" +
                    (_lastSettingsLoad.Error ?? _lastSettingsLoad.Status.ToString()));
            }
        }

        private void RefreshCommittedUiAfterIdle()
        {
            if (_isBusy) return;
            ApplySettingsToControls();
            LoadEnvironmentInfo();
            UpdateActionEligibilityUi();
        }

        internal static string BuildPartialApplyStageSummary(KioskApplyResult res)
        {
            if (res == null) return string.Empty;
            List<string> done = new List<string>();
            List<string> indeterminate = new List<string>();
            List<string> pending = new List<string>();

            if (res.HomepagePrepared) done.Add("首頁與目錄權限準備");
            else pending.Add("首頁與目錄權限準備");

            bool aaIndeterminate = res.AccessResult != null && res.AccessResult.OutcomeIndeterminate;
            bool queryStageFailed = string.Equals(res.FailedStage, "查詢 Assigned Access", StringComparison.Ordinal);
            bool sidResolved = !string.IsNullOrWhiteSpace(res.KioskSid);
            if (res.AssignedAccessApplied)
            {
                done.Add("Assigned Access 套用");
                if (sidResolved) done.Add("目標帳號／SID 辨識");
                else pending.Add("目標帳號／SID 辨識");
            }
            else if (aaIndeterminate && queryStageFailed)
            {
                indeterminate.Add("Assigned Access 查詢結果不確定，套用尚未執行");
                pending.Add("Assigned Access 套用");
                pending.Add("目標帳號／SID 辨識");
            }
            else if (aaIndeterminate)
            {
                indeterminate.Add("Assigned Access 套用結果不確定");
                pending.Add("目標帳號／SID 辨識");
            }
            else
            {
                pending.Add("Assigned Access 套用");
                pending.Add("目標帳號／SID 辨識");
            }

            if (res.GpoWriteSucceeded) done.Add("使用者 GPO 寫入");
            else pending.Add("使用者 GPO 寫入");

            if (res.GpoReadBackVerified) done.Add("GPO 讀回驗證");
            else pending.Add("GPO 讀回驗證");

            if (res.GpUpdateSucceeded) done.Add("gpupdate /force");
            else pending.Add("gpupdate /force");

            if (res.SettingsSaved) done.Add("設定檔 settings.json 儲存");
            else pending.Add("設定檔 settings.json 儲存");

            StringBuilder sb = new StringBuilder();
            if (done.Count > 0)
            {
                sb.AppendLine("已完成階段：" + string.Join("、", done.ToArray()));
            }
            if (indeterminate.Count > 0)
            {
                sb.AppendLine("結果不確定階段：" + string.Join("、", indeterminate.ToArray()));
            }
            if (pending.Count > 0)
            {
                sb.Append("未完成階段：" + string.Join("、", pending.ToArray()));
            }
            return sb.ToString().Trim();
        }

        internal static string BuildApplyFailureDetail(KioskApplyResult res)
        {
            string stageSummary = BuildPartialApplyStageSummary(res);
            bool aaIndeterminate = res != null && res.AccessResult != null && res.AccessResult.OutcomeIndeterminate;
            bool queryStageFailed = res != null && string.Equals(res.FailedStage, "查詢 Assigned Access", StringComparison.Ordinal);
            string indeterminateNote;
            if (aaIndeterminate && queryStageFailed)
            {
                indeterminateNote = "\n\n注意：Assigned Access 前置查詢結果不確定，套用尚未執行；請先重新檢查狀態或查看診斷資訊後再操作。";
            }
            else if (aaIndeterminate)
            {
                indeterminateNote = "\n\n注意：Assigned Access 套用結果不確定，請先重新檢查狀態或查看診斷資訊，必要時重新完整套用。";
            }
            else
            {
                indeterminateNote = "\n\n請查看狀態檢查與操作紀錄以確認實際系統狀態，必要時重新完整套用。";
            }

            return string.Format("失敗階段：{0}\n原因：{1}{2}{3}",
                res == null ? "-" : (res.FailedStage ?? "-"),
                res == null ? "未知錯誤" : (res.Error ?? "未知錯誤"),
                string.IsNullOrEmpty(stageSummary) ? string.Empty : ("\n\n" + stageSummary),
                indeterminateNote);
        }

        internal static string BuildPartialWhitelistStageSummary(KioskUpdateWhitelistResult res)
        {
            return BuildPartialWhitelistStageSummary(res, false);
        }

        internal static string BuildPartialWhitelistStageSummary(KioskUpdateWhitelistResult res, bool homepageAndSettingsAlreadyDone)
        {
            if (res == null) return string.Empty;
            List<string> done = new List<string>();
            List<string> pending = new List<string>();

            if (homepageAndSettingsAlreadyDone)
            {
                done.Add("首頁與設定檔 settings.json 更新");
            }

            if (res.GpoWriteSucceeded) done.Add("使用者 GPO 寫入");
            else pending.Add("使用者 GPO 寫入");

            if (res.GpoReadBackVerified) done.Add("GPO 讀回驗證");
            else pending.Add("GPO 讀回驗證");

            if (res.GpUpdateSucceeded) done.Add("gpupdate /force");
            else pending.Add("gpupdate /force");

            if (!homepageAndSettingsAlreadyDone)
            {
                if (res.SettingsSaved) done.Add("設定檔 settings.json 儲存");
                else pending.Add("設定檔 settings.json 儲存");
            }

            if (done.Count == 0)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("已完成階段：" + string.Join("、", done.ToArray()));
            if (pending.Count > 0)
            {
                sb.Append("未完成階段：" + string.Join("、", pending.ToArray()));
            }
            return sb.ToString().Trim();
        }

        private void HandleFullApplyResultOnUi(KioskApplyResult res, KioskSettings appliedSettings, string appliedMode, bool fromReenable)
        {
            if (res.Ok)
            {
                _sessionWriteLock = false;
                CommitAppliedSettingsState();
            }
            else if (fromReenable)
            {
                // Keep startup write restrictions locked even if AA already became ManagedByKioskSetup before failing!
                _sessionWriteLock = true;
            }

            Color doneColor = res.Ok ? ColSuccess : (res.Cancelled ? ColWarn : ColDanger);
            string doneText = res.Ok
                ? (fromReenable ? "已依原設定重新啟用專用模式。" : "設定套用完成。")
                : (res.Cancelled ? "已取消本次套用" : ("套用失敗：" + (res.FailedStage ?? "錯誤")));
            SetBusy(false, doneText, doneColor);

            if (res.Ok)
            {
                RefreshCommittedUiAfterIdle();
            }

            if (res.Cancelled)
            {
                MessageBox.Show(this, "已取消本次套用，未修改系統設定。", "已取消",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (!res.Ok)
            {
                string detail = BuildApplyFailureDetail(res);
                if (fromReenable)
                {
                    detail += "\n\n（依原設定重新啟用未完整成功，本次工作階段已維持鎖定一般編輯與套用；請檢視診斷或關閉程式後重新開啟。）";
                }
                AppendLog("套用失敗：" + detail.Replace("\n", " "));
                MessageBox.Show(this, detail, fromReenable ? "重新啟用未完成" : "套用未完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            else
            {
                string extra = string.Empty;
                if (res.DeletedEmptyMachineUrlBlocklist)
                {
                    extra += "\n• 已依確認移除整機空白 URLBlocklist 機碼。";
                }
                if (fromReenable)
                {
                    extra += "\n• 已保留原本的 website 與 index.html 首頁檔案。";
                }
                if (res.ShortcutCreated)
                {
                    extra += "\n• 已建立管理員桌面捷徑：" + res.ShortcutPath;
                }
                else if (!string.IsNullOrEmpty(res.ShortcutError))
                {
                    extra += "\n• 注意：桌面捷徑建立失敗：" + res.ShortcutError;
                }

                string headline = fromReenable
                    ? "已依原設定重新啟用圖書館專用模式！"
                    : "圖書館專用模式設定已寫入完成！";
                DialogResult reboot = MessageBox.Show(
                    this,
                    string.Format(
                        "{0}\n\n目標帳號：{1}{2}\n\n" +
                        "請登出再登入 Kiosk，或重新啟動電腦讓最新設定與網站限制生效。\n是否立即重新啟動？",
                        headline,
                        res.KioskAccount ?? "-",
                        extra),
                    fromReenable ? "重新啟用完成" : "套用完成",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information,
                    MessageBoxDefaultButton.Button2);

                if (reboot == DialogResult.Yes)
                {
                    KioskWorkflow.RestartComputer();
                }
            }

            RefreshLiveStatusAsync(!res.Ok);
        }

        private PreflightUrlBlocklistDecision PromptMachineUrlBlocklist(MachineUrlBlocklistCheckResult check)
        {
            PreflightUrlBlocklistDecision decision = PreflightUrlBlocklistDecision.Cancel;
            Action showPrompt = delegate
            {
                if (check.State == MachineUrlBlocklistState.Empty)
                {
                    DialogResult dr = MessageBox.Show(
                        this,
                        "套用前檢查發現電腦內有一個空白的 Edge 整機封鎖原則機碼：\n" +
                        @"HKLM\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist" + "\n\n" +
                        "該機碼目前完全空白（沒有任何規則或子機碼）。\n" +
                        "移除此空白機碼可避免影響圖書館專用模式的網址封鎖生效。\n\n" +
                        "是否移除這個空白機碼並繼續套用？\n" +
                        "• 按「是」：移除空白機碼並繼續套用\n" +
                        "• 按「否」：不刪除並取消本次套用",
                        "移除空白政策機碼確認",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2);
                    decision = dr == DialogResult.Yes
                        ? PreflightUrlBlocklistDecision.DeleteEmptyAndContinue
                        : PreflightUrlBlocklistDecision.Cancel;
                }
                else if (check.State == MachineUrlBlocklistState.HasRules)
                {
                    DialogResult dr = MessageBox.Show(
                        this,
                        "套用前檢查發現電腦內已有整機 Edge 封鎖原則規則：\n" +
                        @"HKLM\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist" + "\n\n" +
                        string.Format("目前包含 {0} 個值、{1} 個子機碼。\n", check.ValueCount, check.SubKeyCount) +
                        "本工具不會修改此機碼，但可能與圖書館專用模式的白名單產生衝突。\n\n" +
                        "是否仍要保留該機碼並繼續套用？",
                        "偵測到既有的整機政策規則",
                        MessageBoxButtons.OKCancel,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2);
                    decision = dr == DialogResult.OK
                        ? PreflightUrlBlocklistDecision.Continue
                        : PreflightUrlBlocklistDecision.Cancel;
                }
            };

            if (this.InvokeRequired) this.Invoke(showPrompt);
            else showPrompt();
            return decision;
        }

        // =====================================================================
        // Uninstall Workflow (Sole Entry in Overview Status Card)
        // =====================================================================
        private void StartRemoveWorkflow()
        {
            if (_isBusy) return;
            if (!_isAdmin)
            {
                PromptNeedAdmin();
                return;
            }

            bool keepData;
            if (!ShowRemoveConfirmDialog(out keepData))
            {
                AppendLog("教師已取消解除圖書館專用模式。");
                return;
            }

            KioskRemoveOptions options = new KioskRemoveOptions();
            options.KioskDirectory = _kioskDirectory;
            options.KeepData = keepData;
            options.Log = delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); };

            SetBusy(true, "正在解除圖書館專用模式，請稍候……");
            AppendLog("=== 開始解除圖書館專用模式 ===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskRemoveResult res;
                try
                {
                    res = KioskWorkflow.RemoveKiosk(options);
                }
                catch (Exception ex)
                {
                    res = new KioskRemoveResult();
                    res.Ok = false;
                    res.FailedStage = "解除專用模式";
                    res.Error = ex.Message;
                }
                SafeUiInvoke(delegate
                {
                    bool shouldCloseAfterKeepDataRemove =
                        keepData && res.Ok && res.NativeRemoveSucceeded && !res.NothingToRemove;

                    if (res.NativeRemoveSucceeded && res.DataCleanupFailed)
                    {
                        SetBusy(false, "專用模式已解除，資料清除未完成", ColDanger);
                        AppendLog(res.Error ?? ("專用模式已解除，資料清除未完成：" + res.DataCleanupError));
                        string partialSummary =
                            "專用模式已解除，資料清除未完成。\n\n" +
                            "原因：" + (res.DataCleanupError ?? "未知錯誤") + "\n\n" +
                            string.Format("• 已刪除檔案：{0} 個；刪除網站目錄 website：{1}；刪除空資料夾：{2}；刪除桌面捷徑：{3}\n\n",
                                res.DeletedFiles.Count,
                                res.DeletedWebsiteDirectory ? "是" : "否",
                                res.DeletedEmptyDirectory ? "是" : "否",
                                res.DeletedShortcut ? "是" : "否") +
                            "Windows 專用模式與瀏覽器限制已成功撤回，仍建議重新啟動電腦一次確認回復正常登入。\n是否立即重新啟動？";
                        DialogResult reboot = MessageBox.Show(
                            this,
                            partialSummary,
                            "專用模式已解除，資料清除未完成",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning,
                            MessageBoxDefaultButton.Button2);
                        if (reboot == DialogResult.Yes)
                        {
                            KioskWorkflow.RestartComputer();
                        }
                    }
                    else
                    {
                        string rmStatusText = !res.Ok
                            ? ("解除失敗：" + (res.FailedStage ?? "錯誤"))
                            : (res.NothingToRemove ? "目前無專用模式設定可解除。" : "解除完成。");
                        Color rmStatusColor = !res.Ok ? ColDanger : (res.NothingToRemove ? ColSecondary : ColSuccess);
                        SetBusy(false, rmStatusText, rmStatusColor);
                        if (!res.Ok)
                        {
                            string detail = string.Format("失敗階段：{0}\n原因：{1}", res.FailedStage ?? "-", res.Error ?? "未知錯誤");
                            AppendLog("解除失敗：" + detail.Replace("\n", " "));
                            MessageBox.Show(this, detail, "解除未完成",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                        else if (res.NothingToRemove)
                        {
                            MessageBox.Show(this, "目前這台電腦尚未啟用圖書館專用模式，無需解除。", "無設定可解除",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            string summary = "已解除圖書館專用模式並撤回瀏覽器限制。\n\n";
                            if (keepData)
                            {
                                summary += "• 已保留首頁檔案／本地網站、設定檔與管理員桌面捷徑。\n";
                                summary += "• 關閉此提示後程式將自動關閉；下次開啟可選擇依原設定重新啟用或清除資料重新設定。\n";
                            }
                            else
                            {
                                summary += string.Format("• 已刪除檔案：{0} 個；刪除網站目錄 website：{1}；刪除空資料夾：{2}；刪除桌面捷徑：{3}\n",
                                    res.DeletedFiles.Count,
                                    res.DeletedWebsiteDirectory ? "是" : "否",
                                    res.DeletedEmptyDirectory ? "是" : "否",
                                    res.DeletedShortcut ? "是" : "否");
                            }
                            summary += "\n建議重新開機一次，確認恢復正常 Windows 登入。\n是否立即重新啟動？";

                            DialogResult reboot = MessageBox.Show(
                                this,
                                summary,
                                "解除完成",
                                MessageBoxButtons.YesNo,
                                MessageBoxIcon.Information,
                                MessageBoxDefaultButton.Button2);
                            if (reboot == DialogResult.Yes)
                            {
                                KioskWorkflow.RestartComputer();
                            }
                        }
                    }

                    if (shouldCloseAfterKeepDataRemove)
                    {
                        AppendLog("已解除專用模式並保留資料，依規劃自動關閉主視窗。");
                        _suppressClosingBlock = true;
                        this.Close();
                        return;
                    }

                    if (!keepData && res.NativeRemoveSucceeded)
                    {
                        _pendingWebsiteSource = null;
                        _pendingWebsiteConfirmedRules = null;
                        _pendingCustomHtmlPath = null;
                        _pendingCustomConfirmedRules = null;
                        _lastSettingsLoad = KioskSettings.LoadWithStatus(_settingsPath);
                        if (!_lastSettingsLoad.IsValid)
                        {
                            _persistedHomepageMode = null;
                            _persistedSettingsSnapshot = null;
                        }
                    }
                    UpdateWebsiteUi();
                    RefreshCustomConfirmedRulesList();
                    UpdateOverviewQuickSummaries();
                    LoadEnvironmentInfo();
                    RefreshLiveStatusAsync(!res.Ok);
                });
            });
        }

        // =====================================================================
        // Homepage Management (Template, Images, Entries, Custom HTML, AI Prompt)
        // =====================================================================
        private void UpdateHomepageModeUi()
        {
            if (_isBusy) return;
            string mode = GetSelectedHomepageModeFromUi();
            bool isTemplate = KioskSettings.IsTemplateMode(mode);
            bool isCustom = KioskSettings.IsCustomHtmlMode(mode);
            bool isWebsite = KioskSettings.IsWebsiteMode(mode);

            pnlTemplateSection.Visible = isTemplate;
            pnlCustomSection.Visible = isCustom;
            pnlWebsiteSection.Visible = isWebsite;
            if (cardSharedAiPrompt != null)
            {
                cardSharedAiPrompt.Visible = isCustom || isWebsite;
            }

            pnlModeTemplateCard.BackColor = isTemplate ? ColPrimarySoft : ColSurface;
            SetBoxBorderColor(pnlModeTemplateCard, isTemplate ? ColPrimary : ColBorder);

            pnlModeCustomCard.BackColor = isCustom ? ColPrimarySoft : ColSurface;
            SetBoxBorderColor(pnlModeCustomCard, isCustom ? ColPrimary : ColBorder);

            pnlModeWebsiteCard.BackColor = isWebsite ? ColPrimarySoft : ColSurface;
            SetBoxBorderColor(pnlModeWebsiteCard, isWebsite ? ColPrimary : ColBorder);

            if (_settings != null)
            {
                _settings.HomepageMode = mode;
            }
            UpdateWebsiteUi();
            RefreshCustomConfirmedRulesList();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void UpdateImageLabels()
        {
            bool hasBg = !string.IsNullOrWhiteSpace(_settings.BackgroundImageDataUri);
            bool hasLogo = !string.IsNullOrWhiteSpace(_settings.LogoImageDataUri);
            lblBgInfo.Text = DescribeDataUri(_settings.BackgroundImageDataUri, "預設柔和藍底");
            lblLogoInfo.Text = DescribeDataUri(_settings.LogoImageDataUri, "未設定");
            bool allowEdit = !_isBusy && !_isBlockingStartupState;
            btnClearBg.Enabled = allowEdit && hasBg;
            btnClearLogo.Enabled = allowEdit && hasLogo;
        }

        private static string DescribeDataUri(string dataUri, string emptyText)
        {
            if (string.IsNullOrWhiteSpace(dataUri)) return emptyText;
            int kb = Math.Max(1, (int)Math.Round(dataUri.Length * 0.75 / 1024.0));
            return string.Format("已內嵌圖片（約 {0} KB）", kb);
        }

        private void PickEmbeddedImage(bool isBackground)
        {
            if (_isBusy) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = isBackground ? "選擇背景圖片（將內嵌至首頁 HTML）" : "選擇校徽 / Logo 圖片（將內嵌至首頁 HTML）";
                ofd.Filter = "圖片檔案 (*.png;*.jpg;*.jpeg;*.gif;*.webp;*.svg;*.bmp)|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.svg;*.bmp|所有檔案 (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string dataUri = LauncherManager.EncodeImageFileToDataUri(ofd.FileName);
                    if (isBackground) _settings.BackgroundImageDataUri = dataUri;
                    else _settings.LogoImageDataUri = dataUri;
                    UpdateImageLabels();
                    AppendLog((isBackground ? "已內嵌背景圖片：" : "已內嵌 Logo 圖片：") + Path.GetFileName(ofd.FileName));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "無法讀取或內嵌圖片：\n" + ex.Message, "圖片錯誤",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void RefreshEntriesListView()
        {
            lvEntries.BeginUpdate();
            lvEntries.Items.Clear();
            for (int i = 0; i < _settings.Entries.Count; i++)
            {
                LauncherEntry e = _settings.Entries[i];
                ListViewItem item = new ListViewItem((i + 1).ToString());
                item.SubItems.Add(e.Name);
                item.SubItems.Add(e.Url);
                string iconLabel = string.IsNullOrWhiteSpace(e.IconImageDataUri)
                    ? ("內建：" + LauncherManager.GetIconDisplayName(e.IconKey))
                    : "自訂圖片";
                item.SubItems.Add(iconLabel);
                item.SubItems.Add(LauncherManager.GetColorDisplayName(e.ColorKey));
                item.Tag = i;
                lvEntries.Items.Add(item);
            }
            lvEntries.EndUpdate();

            int cols = LauncherManager.GetDefaultColumnCount(_settings.Entries.Count);
            lblGridHint.Text = string.Format("目前 {0} 個按鈕（寬螢幕 {1} 欄自動排版，自動加入白名單）",
                _settings.Entries.Count, cols);
            ResizeEntriesColumns();
        }

        internal void ResizeEntriesColumns()
        {
            if (_resizingEntriesColumns || lvEntries == null || lvEntries.Columns.Count < 5)
            {
                return;
            }
            int avail = lvEntries.ClientSize.Width - 6;
            if (avail <= 0)
            {
                return;
            }

            _resizingEntriesColumns = true;
            try
            {
                // Ensure each header text is never clipped across 100%/125%/150% DPI
                int minOrder = Math.Max(68, MeasureHeaderMinWidth(lvEntries, 0, 24));
                int minName = Math.Max(180, MeasureHeaderMinWidth(lvEntries, 1, 56));
                int minUrl = Math.Max(260, MeasureHeaderMinWidth(lvEntries, 2, 120));
                int minIcon = Math.Max(152, MeasureHeaderMinWidth(lvEntries, 3, 48));
                int minColor = Math.Max(108, MeasureHeaderMinWidth(lvEntries, 4, 34));

                int wOrder = Math.Min(Math.Max(minOrder, (int)(avail * 0.06)), 96);
                int wColor = Math.Min(Math.Max(minColor, (int)(avail * 0.11)), 155);
                int wIcon = Math.Min(Math.Max(minIcon, (int)(avail * 0.16)), 220);
                int wName = Math.Min(Math.Max(minName, (int)(avail * 0.22)), 320);
                int wUrl = Math.Max(minUrl, avail - wOrder - wName - wIcon - wColor);

                lvEntries.BeginUpdate();
                lvEntries.Columns[0].Width = wOrder;
                lvEntries.Columns[1].Width = wName;
                lvEntries.Columns[2].Width = wUrl;
                lvEntries.Columns[3].Width = wIcon;
                lvEntries.Columns[4].Width = wColor;
                lvEntries.EndUpdate();
            }
            finally
            {
                _resizingEntriesColumns = false;
            }
        }

        private static int MeasureHeaderMinWidth(ListView lv, int colIndex, int extraPad)
        {
            string text = lv.Columns[colIndex].Text ?? string.Empty;
            Size sz = TextRenderer.MeasureText(text, lv.Font);
            return sz.Width + extraPad;
        }

        private static string FormatRuleListBoxDisplay(string rawRule)
        {
            if (rawRule == null) return InvalidNullRuleDisplayMarker;
            if (rawRule.Trim().Length == 0) return InvalidBlankRuleDisplayMarker;
            return rawRule;
        }

        private void RefreshCustomConfirmedRulesList()
        {
            List<string> rules = GetEffectiveConfirmedRulesForUiMode(KioskSettings.ModeCustomHtml);
            lstCustomConfirmedRules.Items.Clear();
            for (int i = 0; i < rules.Count; i++)
            {
                lstCustomConfirmedRules.Items.Add(FormatRuleListBoxDisplay(rules[i]));
            }
            bool hasValidPersistedCustom =
                _lastSettingsLoad != null &&
                _lastSettingsLoad.IsValid &&
                KioskSettings.IsCustomHtmlMode(_persistedHomepageMode) &&
                LauncherManager.HasValidWebsiteEntry(_kioskDirectory);

            if (!string.IsNullOrWhiteSpace(_pendingCustomHtmlPath))
            {
                bool isFreshBlank = (EvaluateOperationalSituation() == OperationalSituation.FreshBlankForFirstApply);
                lblCustomHtmlStatus.Text = string.Format(
                    isFreshBlank
                        ? "已選取來源（尚未套用）：{0}（已確認 {1} 條候選規則，請點選右下角「套用設定 → D. 完整套用所有設定」）"
                        : "已選取來源（尚未套用）：{0}（已確認 {1} 條候選規則，請按「更新首頁」或「套用設定」）",
                    Path.GetFileName(_pendingCustomHtmlPath),
                    rules.Count);
            }
            else if (hasValidPersistedCustom)
            {
                lblCustomHtmlStatus.Text = string.Format("已就緒：website\\index.html（共 {0} 條已確認候選規則）",
                    rules.Count);
            }
            else
            {
                lblCustomHtmlStatus.Text = "尚未選擇自訂網頁檔。請選擇單一 .html 檔案（更新後將完整置換並部署為 website\\index.html）。";
            }

            if (btnClearPendingCustomHtml != null)
            {
                btnClearPendingCustomHtml.Visible = !string.IsNullOrWhiteSpace(_pendingCustomHtmlPath);
                btnClearPendingCustomHtml.Enabled = !_isBusy && !_isBlockingStartupState && !string.IsNullOrWhiteSpace(_pendingCustomHtmlPath);
            }
        }

        private void ClearPendingCustomHtmlSource()
        {
            if (_isBusy || string.IsNullOrWhiteSpace(_pendingCustomHtmlPath)) return;
            _pendingCustomHtmlPath = null;
            _pendingCustomConfirmedRules = null;
            txtCustomWarnings.Text = "匯入後將列出靜態檢查到的外部或相對資源引用提示（不分析動態 JavaScript）。";
            RefreshCustomConfirmedRulesList();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
            AppendLog("已取消暫選的自訂 HTML 檔案（原設定未受影響）。");
            UpdateLatestStatus("已取消暫選的自訂 HTML 檔案", ColSecondary);
        }

        private void UpdateWebsiteUi()
        {
            if (lblWebsiteStatus == null || pnlWebsiteStatusBanner == null) return;

            string websiteDir = KioskAccess.GetWebsiteDirectory(_kioskDirectory);
            string entryPath = Path.Combine(websiteDir, "index.html");
            bool hasPersistedWebsiteEntry =
                _lastSettingsLoad != null &&
                _lastSettingsLoad.IsValid &&
                KioskSettings.IsWebsiteMode(_persistedHomepageMode) &&
                LauncherManager.HasValidWebsiteEntry(_kioskDirectory);

            lblWebsiteEntryPath.Text = string.Format(
                "入口：{0}（完整網站模式必要規則：{1}）",
                entryPath,
                KioskAccess.GetWebsiteDirectoryUri(_kioskDirectory));

            if (_pendingWebsiteSource != null)
            {
                string kindText = _pendingWebsiteSource.SourceKind == WebsiteImportSourceKind.ZipFile ? "ZIP 壓縮檔" : "網站資料夾";
                string replaceNote = Directory.Exists(websiteDir) ? "（套用時將完整置換既有 website 資料夾）" : string.Empty;
                bool isFreshBlank = (EvaluateOperationalSituation() == OperationalSituation.FreshBlankForFirstApply);
                string nextActionHint = isFreshBlank
                    ? "請點選右下角「套用設定 → D. 完整套用所有設定」完成匯入與啟用。"
                    : "請按右上角「更新首頁」或右下角「套用設定」完成匯入與切換。";
                lblWebsiteStatus.Text = string.Format(
                    "已選取來源（尚未套用）：[{0}] {1}（共 {2} 個檔案）{3}\r\n{4}",
                    kindText,
                    _pendingWebsiteSource.SourcePath,
                    _pendingWebsiteSource.FileCount,
                    replaceNote,
                    nextActionHint);
                pnlWebsiteStatusBanner.BackColor = ColPrimarySoft;
                SetBoxBorderColor(pnlWebsiteStatusBanner, ColPrimary);
                lblWebsiteStatus.ForeColor = ColText;
            }
            else if (hasPersistedWebsiteEntry)
            {
                lblWebsiteStatus.Text = string.Format(
                    "已匯入並就緒：{0}\r\n若只需修改已匯入網站的網頁或增減 PDF／影片，請直接點選「開啟網站資料夾」管理，無須重新匯入。",
                    entryPath);
                pnlWebsiteStatusBanner.BackColor = ColSuccessBg;
                SetBoxBorderColor(pnlWebsiteStatusBanner, ColSuccessBorder);
                lblWebsiteStatus.ForeColor = ColSuccess;
            }
            else
            {
                lblWebsiteStatus.Text = "尚未匯入本地網站來源。請選擇直接包含 index.html 的網站資料夾，或 ZIP 壓縮檔。";
                pnlWebsiteStatusBanner.BackColor = ColSubtleBg;
                SetBoxBorderColor(pnlWebsiteStatusBanner, ColInputBorder);
                lblWebsiteStatus.ForeColor = ColText;
            }

            UpdateWebsiteButtonsState();
            RefreshWebsiteConfirmedRulesList();
        }

        private void RefreshWebsiteConfirmedRulesList()
        {
            if (lstWebsiteConfirmedRules == null) return;
            List<string> rules = GetEffectiveConfirmedRulesForUiMode(KioskSettings.ModeWebsiteDirectory);
            lstWebsiteConfirmedRules.Items.Clear();
            for (int i = 0; i < rules.Count; i++)
            {
                lstWebsiteConfirmedRules.Items.Add(FormatRuleListBoxDisplay(rules[i]));
            }
        }

        private void RemoveSelectedWebsiteRule()
        {
            if (_isBusy || lstWebsiteConfirmedRules == null) return;
            int idx = lstWebsiteConfirmedRules.SelectedIndex;
            if (idx < 0) return;

            if (_pendingWebsiteSource != null)
            {
                if (_pendingWebsiteConfirmedRules != null && idx < _pendingWebsiteConfirmedRules.Count)
                {
                    _pendingWebsiteConfirmedRules.RemoveAt(idx);
                }
            }
            else if (!string.IsNullOrEmpty(_persistedHomepageMode) &&
                     KioskSettings.IsWebsiteMode(_persistedHomepageMode) &&
                     _settings != null &&
                     _settings.CustomHtmlConfirmedRules != null &&
                     idx < _settings.CustomHtmlConfirmedRules.Count)
            {
                _settings.CustomHtmlConfirmedRules.RemoveAt(idx);
            }
            else
            {
                return;
            }

            RefreshWebsiteConfirmedRulesList();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void UpdateWebsiteButtonsState()
        {
            if (btnOpenWebsiteDir == null || btnClearPendingWebsite == null) return;
            string websiteDir = KioskAccess.GetWebsiteDirectory(_kioskDirectory);
            btnOpenWebsiteDir.Enabled = !_isBusy && Directory.Exists(websiteDir);
            btnClearPendingWebsite.Visible = _pendingWebsiteSource != null;
            btnClearPendingWebsite.Enabled = !_isBusy && !_isBlockingStartupState && _pendingWebsiteSource != null;
        }

        private void PickWebsiteFolder()
        {
            if (_isBusy) return;
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "選擇包含 index.html 的本地網站根目錄";
                fbd.ShowNewFolderButton = false;
                if (fbd.ShowDialog(this) != DialogResult.OK) return;

                string selectedPath = fbd.SelectedPath;
                SetBusy(true, "正在檢查網站資料夾安全性並分析入口 index.html，請稍候……");
                AppendLog("開始檢查本地網站資料夾：" + selectedPath);

                ThreadPool.QueueUserWorkItem(delegate
                {
                    WebsiteImportValidation validation = null;
                    HtmlImportAnalysis analysis = null;
                    Exception error = null;
                    try
                    {
                        validation = LauncherManager.ValidateWebsiteFolderSource(selectedPath, _kioskDirectory);
                        analysis = LauncherManager.AnalyzeWebsiteEntry(validation);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }

                    if (error != null)
                    {
                        SafeUiInvoke(delegate
                        {
                            AppendLog("網站資料夾檢查失敗：" + error.Message);
                            SetBusy(false, "網站來源檢查未通過", ColDanger);
                            MessageBox.Show(this, "無法使用選取的網站資料夾：\n" + error.Message, "網站來源檢查失敗",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                        return;
                    }

                    List<string> confirmedRules = null;
                    bool userConfirmed = false;
                    Action promptDialog = delegate
                    {
                        List<string> picked;
                        userConfirmed = ShowCustomHtmlImportConfirmDialog(analysis, true, out picked);
                        confirmedRules = picked;
                    };
                    if (this.InvokeRequired) this.Invoke(promptDialog);
                    else promptDialog();

                    if (!userConfirmed)
                    {
                        SafeUiInvoke(delegate
                        {
                            AppendLog("已取消選取網站資料夾（未變更既有首頁、設定檔或候選規則）。");
                            SetBusy(false, "已取消選取網站資料夾", ColWarn);
                        });
                        return;
                    }

                    SafeUiInvoke(delegate
                    {
                        _pendingWebsiteSource = validation;
                        _pendingWebsiteConfirmedRules = confirmedRules ?? new List<string>();
                        if (txtWebsiteWarnings != null)
                        {
                            txtWebsiteWarnings.Text = analysis.ResourceWarnings.Count > 0
                                ? string.Join(Environment.NewLine, analysis.ResourceWarnings.ToArray())
                                : "入口 index.html 未偵測到外部資源引用（僅分析入口，其他子頁、動態連結或轉址請視需要手動補充或匯入 TXT）。";
                        }
                        bool isFreshBlank = (EvaluateOperationalSituation() == OperationalSituation.FreshBlankForFirstApply);
                        SetBusy(false, isFreshBlank ? "已選取網站來源（尚未套用，請點選套用設定執行 D）" : "已選取網站來源（尚未套用）", ColPrimary);
                        if (!rdoModeWebsite.Checked)
                        {
                            rdoModeWebsite.Checked = true;
                        }
                        UpdateWebsiteUi();
                        RefreshWhitelistPreviewFromUi();
                        UpdateOverviewQuickSummaries();
                        AppendLog(string.Format("已選取網站資料夾（尚未套用）：{0}（共 {1} 個檔案，{2} 個子目錄，入口確認 {3} 條候選規則）",
                            validation.SourcePath, validation.FileCount, validation.DirectoryCount, _pendingWebsiteConfirmedRules.Count));
                    });
                });
            }
        }

        private void PickWebsiteZip()
        {
            if (_isBusy) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "選擇本地網站 ZIP 壓縮檔";
                ofd.Filter = "ZIP 壓縮檔 (*.zip)|*.zip|所有檔案 (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                string selectedZip = ofd.FileName;
                SetBusy(true, "正在檢查網站 ZIP 安全性並分析入口 index.html，請稍候……");
                AppendLog("開始檢查本地網站 ZIP 壓縮檔：" + selectedZip);

                ThreadPool.QueueUserWorkItem(delegate
                {
                    WebsiteImportValidation validation = null;
                    HtmlImportAnalysis analysis = null;
                    Exception error = null;
                    try
                    {
                        validation = LauncherManager.ValidateWebsiteZipSource(selectedZip, _kioskDirectory);
                        analysis = LauncherManager.AnalyzeWebsiteEntry(validation);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }

                    if (error != null)
                    {
                        SafeUiInvoke(delegate
                        {
                            AppendLog("網站 ZIP 檢查失敗：" + error.Message);
                            SetBusy(false, "網站 ZIP 檢查未通過", ColDanger);
                            MessageBox.Show(this, "無法使用選取的 ZIP 壓縮檔：\n" + error.Message, "網站 ZIP 檢查失敗",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                        return;
                    }

                    List<string> confirmedRules = null;
                    bool userConfirmed = false;
                    Action promptDialog = delegate
                    {
                        List<string> picked;
                        userConfirmed = ShowCustomHtmlImportConfirmDialog(analysis, true, out picked);
                        confirmedRules = picked;
                    };
                    if (this.InvokeRequired) this.Invoke(promptDialog);
                    else promptDialog();

                    if (!userConfirmed)
                    {
                        SafeUiInvoke(delegate
                        {
                            AppendLog("已取消選取網站 ZIP（未變更既有首頁、設定檔或候選規則）。");
                            SetBusy(false, "已取消選取網站 ZIP", ColWarn);
                        });
                        return;
                    }

                    SafeUiInvoke(delegate
                    {
                        _pendingWebsiteSource = validation;
                        _pendingWebsiteConfirmedRules = confirmedRules ?? new List<string>();
                        if (txtWebsiteWarnings != null)
                        {
                            txtWebsiteWarnings.Text = analysis.ResourceWarnings.Count > 0
                                ? string.Join(Environment.NewLine, analysis.ResourceWarnings.ToArray())
                                : "入口 index.html 未偵測到外部資源引用（僅分析入口，其他子頁、動態連結或轉址請視需要手動補充或匯入 TXT）。";
                        }
                        bool isFreshBlank = (EvaluateOperationalSituation() == OperationalSituation.FreshBlankForFirstApply);
                        SetBusy(false, isFreshBlank ? "已選取網站 ZIP（尚未套用，請點選套用設定執行 D）" : "已選取網站 ZIP（尚未套用）", ColPrimary);
                        if (!rdoModeWebsite.Checked)
                        {
                            rdoModeWebsite.Checked = true;
                        }
                        UpdateWebsiteUi();
                        RefreshWhitelistPreviewFromUi();
                        UpdateOverviewQuickSummaries();
                        AppendLog(string.Format("已選取網站 ZIP（尚未套用）：{0}（共 {1} 個檔案{2}，入口確認 {3} 條候選規則）",
                            validation.SourcePath,
                            validation.FileCount,
                            string.IsNullOrEmpty(validation.ZipRootPrefix) ? string.Empty : ("，自動展開單層目錄 " + validation.ZipRootPrefix),
                            _pendingWebsiteConfirmedRules.Count));
                    });
                });
            }
        }

        private void ClearPendingWebsiteSource()
        {
            if (_isBusy || _pendingWebsiteSource == null) return;
            _pendingWebsiteSource = null;
            _pendingWebsiteConfirmedRules = null;
            if (txtWebsiteWarnings != null)
            {
                txtWebsiteWarnings.Text = "匯入時僅分析入口 index.html 之靜態外部連結；其他子頁、動態連結、轉址或外部資源請於「白名單管理」手動補充或匯入 TXT。";
            }
            UpdateWebsiteUi();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
            AppendLog("已取消暫選的本地網站來源（原設定未受影響）。");
            UpdateLatestStatus("已取消暫選的網站來源", ColSecondary);
        }

        private void OpenWebsiteDirectory()
        {
            if (_isBusy) return;
            try
            {
                string websiteDir = KioskAccess.GetWebsiteDirectory(_kioskDirectory);
                if (!Directory.Exists(websiteDir))
                {
                    bool isFreshBlank = (EvaluateOperationalSituation() == OperationalSituation.FreshBlankForFirstApply);
                    string hint = isFreshBlank
                        ? "網站資料夾尚未建立：\n" + websiteDir + "\n\n請先匯入網站資料夾或 ZIP，再點選右下角「套用設定 → D. 完整套用所有設定」。"
                        : "網站資料夾尚未建立：\n" + websiteDir + "\n\n請先匯入網站資料夾或 ZIP 並按「更新首頁」或「套用設定」。";
                    MessageBox.Show(this, hint, "開啟網站資料夾", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Process.Start("explorer.exe", websiteDir);
            }
            catch (Exception ex)
            {
                AppendLog("開啟網站資料夾失敗：" + ex.Message);
            }
        }

        private void AddEntry()
        {
            if (_isBusy) return;
            LauncherEntry entry = ShowEntryEditDialog(null);
            if (entry == null) return;
            _settings.Entries.Add(entry);
            RefreshEntriesListView();
            SelectEntryRow(_settings.Entries.Count - 1);
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void EditSelectedEntry()
        {
            if (_isBusy) return;
            if (lvEntries.SelectedIndices.Count == 0) return;
            int idx = lvEntries.SelectedIndices[0];
            LauncherEntry updated = ShowEntryEditDialog(_settings.Entries[idx]);
            if (updated == null) return;
            _settings.Entries[idx] = updated;
            RefreshEntriesListView();
            SelectEntryRow(idx);
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void DeleteSelectedEntry()
        {
            if (_isBusy) return;
            if (lvEntries.SelectedIndices.Count == 0) return;
            int idx = lvEntries.SelectedIndices[0];
            LauncherEntry target = _settings.Entries[idx];
            DialogResult dr = MessageBox.Show(
                this,
                string.Format("確定要刪除網站按鈕「{0}」嗎？\n（刪除後首頁自動白名單會重新計算，不會影響其他按鈕或手動補充的網址。）", target.Name),
                "刪除網站按鈕",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (dr != DialogResult.Yes) return;

            _settings.Entries.RemoveAt(idx);
            RefreshEntriesListView();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        internal void MoveSelectedEntry(int delta)
        {
            if (_isBusy) return;
            if (lvEntries.SelectedIndices.Count == 0) return;
            int idx = lvEntries.SelectedIndices[0];
            int targetIdx = idx + delta;
            if (targetIdx < 0 || targetIdx >= _settings.Entries.Count) return;

            LauncherEntry tmp = _settings.Entries[idx];
            _settings.Entries[idx] = _settings.Entries[targetIdx];
            _settings.Entries[targetIdx] = tmp;

            RefreshEntriesListView();
            SelectEntryRow(targetIdx);
        }

        private void SelectEntryRow(int index)
        {
            if (index >= 0 && index < lvEntries.Items.Count)
            {
                lvEntries.Items[index].Selected = true;
                lvEntries.Items[index].Focused = true;
                lvEntries.EnsureVisible(index);
            }
        }

        private void ImportCustomHtml()
        {
            if (_isBusy) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "選擇自包含的單一 HTML 檔案";
                ofd.Filter = "HTML 檔案 (*.html;*.htm)|*.html;*.htm|所有檔案 (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                string selectedPath = ofd.FileName;
                SetBusy(true, "正在分析自訂網頁，請稍候……");
                AppendLog("開始分析自訂 HTML 檔案：" + selectedPath);

                ThreadPool.QueueUserWorkItem(delegate
                {
                    HtmlImportAnalysis analysis = null;
                    Exception analyzeError = null;

                    try
                    {
                        if (LauncherManager.IsReparsePoint(selectedPath))
                        {
                            throw new InvalidOperationException("選取的 HTML 檔案為符號連結，基於安全考量已拒絕匯入。");
                        }
                        analysis = LauncherManager.AnalyzeCustomHtmlFile(selectedPath);
                    }
                    catch (Exception ex)
                    {
                        analyzeError = ex;
                    }

                    if (analyzeError != null)
                    {
                        SafeUiInvoke(delegate
                        {
                            AppendLog("分析自訂 HTML 失敗：" + analyzeError.Message);
                            SetBusy(false, "分析自訂 HTML 失敗", ColDanger);
                            MessageBox.Show(this, "分析 HTML 失敗：\n" + analyzeError.Message, "匯入錯誤",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                        });
                        return;
                    }

                    List<string> confirmedRules = null;
                    bool userConfirmed = false;
                    Action promptDialog = delegate
                    {
                        List<string> picked;
                        userConfirmed = ShowCustomHtmlImportConfirmDialog(analysis, out picked);
                        confirmedRules = picked;
                    };
                    if (this.InvokeRequired) this.Invoke(promptDialog);
                    else promptDialog();

                    if (!userConfirmed)
                    {
                        SafeUiInvoke(delegate
                        {
                            AppendLog("已取消選取自訂 HTML（未變更既有首頁、設定檔或候選規則）。");
                            SetBusy(false, "已取消選取自訂 HTML", ColWarn);
                        });
                        return;
                    }

                    // V1.2: Never write website, settings.json, or GPO on import confirmation — stage in memory only!
                    SafeUiInvoke(delegate
                    {
                        _pendingCustomHtmlPath = selectedPath;
                        _pendingCustomConfirmedRules = confirmedRules ?? new List<string>();
                        txtCustomWarnings.Text = analysis.ResourceWarnings.Count > 0
                            ? string.Join(Environment.NewLine, analysis.ResourceWarnings.ToArray())
                            : "未偵測到外部 script/link/img/iframe 或相對資源引用。（仍建議於專用模式實機測試。）";
                        bool isFreshBlank = (EvaluateOperationalSituation() == OperationalSituation.FreshBlankForFirstApply);
                        SetBusy(
                            false,
                            isFreshBlank
                                ? "已選取自訂網頁（尚未套用，請點選套用設定執行 D）"
                                : "已選取自訂網頁（尚未套用，請按更新首頁或套用設定）",
                            ColPrimary);
                        if (!rdoModeCustomHtml.Checked) rdoModeCustomHtml.Checked = true;
                        RefreshCustomConfirmedRulesList();
                        RefreshWhitelistPreviewFromUi();
                        UpdateOverviewQuickSummaries();
                        AppendLog(string.Format("已選取自訂 HTML（暫存待更新，尚未寫入正式檔案與設定檔）：{0}（確認 {1} 條候選規則）",
                            selectedPath, _pendingCustomConfirmedRules.Count));
                    });
                });
            }
        }

        private void RemoveSelectedCustomRule()
        {
            if (_isBusy) return;
            int idx = lstCustomConfirmedRules.SelectedIndex;
            if (idx < 0) return;

            if (!string.IsNullOrWhiteSpace(_pendingCustomHtmlPath))
            {
                if (_pendingCustomConfirmedRules != null && idx < _pendingCustomConfirmedRules.Count)
                {
                    _pendingCustomConfirmedRules.RemoveAt(idx);
                }
            }
            else if (!string.IsNullOrEmpty(_persistedHomepageMode) &&
                     KioskSettings.IsCustomHtmlMode(_persistedHomepageMode) &&
                     _settings != null &&
                     _settings.CustomHtmlConfirmedRules != null &&
                     idx < _settings.CustomHtmlConfirmedRules.Count)
            {
                _settings.CustomHtmlConfirmedRules.RemoveAt(idx);
            }
            else
            {
                return;
            }

            RefreshCustomConfirmedRulesList();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void CopyAiPromptToClipboard()
        {
            if (_isBusy) return;
            try
            {
                Clipboard.SetText(LauncherManager.GetEmbeddedAiPromptText());
                AppendLog("已複製 AI 首頁生成提示稿至剪貼簿。");
                MessageBox.Show(this, "已複製 AI 首頁生成提示稿，可直接貼給 AI 工具使用。", "已複製",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "複製失敗：\n" + ex.Message, "剪貼簿錯誤",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ExportAiPromptToFile()
        {
            if (_isBusy) return;
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = "匯出 AI 首頁生成規範 TXT";
                sfd.FileName = "AI首頁生成規範.txt";
                sfd.Filter = "文字檔案 (*.txt)|*.txt";
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(sfd.FileName, LauncherManager.GetEmbeddedAiPromptText() + Environment.NewLine,
                        new UTF8Encoding(false));
                    AppendLog("已匯出 AI 首頁生成提示稿：" + sfd.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "匯出失敗：\n" + ex.Message, "匯出錯誤",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ImportWhitelistTxt()
        {
            if (_isBusy || _isBlockingStartupState) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "選擇白名單規則文字檔 (.txt，UTF-8 每行一筆明確 HTTP/HTTPS 規則)";
                ofd.Filter = "文字檔案 (*.txt)|*.txt|所有檔案 (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                string filePath = ofd.FileName;
                // Capture current unsaved UI edits before entering background thread (preserve invalid display markers untouched).
                List<string> currentManualDisplay = new List<string>();
                List<string> existingRulesForDedup = new List<string>();
                string[] existingUiLines = (txtManualRules.Text ?? string.Empty).Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
                for (int i = 0; i < existingUiLines.Length; i++)
                {
                    string t = existingUiLines[i].Trim();
                    if (t.Length == 0) continue;
                    currentManualDisplay.Add(t);
                    if (!string.Equals(t, InvalidNullRuleDisplayMarker, StringComparison.Ordinal) &&
                        !string.Equals(t, InvalidBlankRuleDisplayMarker, StringComparison.Ordinal))
                    {
                        existingRulesForDedup.Add(t);
                    }
                }

                SetBusy(true, "正在讀取並驗證白名單 TXT，請稍候……");
                AppendLog("開始讀取白名單 TXT：" + filePath);

                ThreadPool.QueueUserWorkItem(delegate
                {
                    WhitelistTxtImportResult importRes = null;
                    Exception readError = null;
                    try
                    {
                        if (LauncherManager.IsReparsePoint(filePath))
                        {
                            throw new InvalidOperationException("選取的 TXT 檔案為符號連結，基於安全考量已拒絕讀取。");
                        }
                        string[] rawLines = File.ReadAllLines(filePath, Encoding.UTF8);
                        importRes = WhitelistManager.ParseManualRulesFromTxtLines(rawLines, existingRulesForDedup);
                    }
                    catch (Exception ex)
                    {
                        readError = ex;
                    }

                    SafeUiInvoke(delegate
                    {
                        if (readError != null)
                        {
                            AppendLog("讀取白名單 TXT 失敗：" + readError.Message);
                            SetBusy(false, "匯入白名單 TXT 失敗", ColDanger);
                            MessageBox.Show(this, "無法讀取選取的 TXT 檔案：\n" + readError.Message, "匯入 TXT 失敗",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }

                        if (importRes.AddedRules.Count > 0)
                        {
                            List<string> mergedUi = new List<string>(currentManualDisplay);
                            mergedUi.AddRange(importRes.AddedRules);
                            _isApplyingSettings = true;
                            try
                            {
                                txtManualRules.Text = string.Join(Environment.NewLine, mergedUi.ToArray());
                            }
                            finally
                            {
                                _isApplyingSettings = false;
                            }
                        }

                        SetBusy(
                            false,
                            string.Format("已匯入 TXT：新增 {0} 筆（尚未套用）", importRes.AddedCount),
                            importRes.InvalidCount > 0 ? ColWarn : ColPrimary);
                        RefreshWhitelistPreviewFromUi();
                        UpdateOverviewQuickSummaries();

                        StringBuilder report = new StringBuilder();
                        report.AppendLine("檔案：" + Path.GetFileName(filePath));
                        report.AppendLine(string.Format("• 新增有效規則：{0} 筆", importRes.AddedCount));
                        report.AppendLine(string.Format("• 略過重複規則：{0} 筆", importRes.DuplicateCount));
                        report.AppendLine(string.Format("• 拒絕無效規則：{0} 筆", importRes.InvalidCount));
                        if (importRes.InvalidLineDetails.Count > 0)
                        {
                            report.AppendLine();
                            report.AppendLine("無效行明細（僅允許明確 http:// 或 https:// 規則，已略過未加入）：");
                            int maxShow = Math.Min(12, importRes.InvalidLineDetails.Count);
                            for (int i = 0; i < maxShow; i++)
                            {
                                report.AppendLine("  " + importRes.InvalidLineDetails[i]);
                            }
                            if (importRes.InvalidLineDetails.Count > maxShow)
                            {
                                report.AppendLine(string.Format("  （其餘尚有 {0} 筆無效行）", importRes.InvalidLineDetails.Count - maxShow));
                            }
                        }
                        report.AppendLine();
                        report.Append("提醒：匯入 TXT 僅追加至目前手動候選清單，尚未寫入 settings.json 或系統白名單；請確認後執行套用。");

                        AppendLog(string.Format("已匯入白名單 TXT ({0})：新增 {1}、重複 {2}、無效 {3}（尚未套用至系統）。",
                            Path.GetFileName(filePath), importRes.AddedCount, importRes.DuplicateCount, importRes.InvalidCount));

                        MessageBox.Show(
                            this,
                            report.ToString(),
                            "匯入白名單 TXT 結果",
                            MessageBoxButtons.OK,
                            importRes.InvalidCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                    });
                });
            }
        }

        // =====================================================================
        // Whitelist Live Merge Preview
        // =====================================================================
        private void RefreshWhitelistPreviewFromUi()
        {
            if (_settings == null || _isBusy) return;

            KioskSettings candidate = BuildCandidateSettingsSnapshot();
            WhitelistSummary summary = WhitelistManager.BuildSummary(_kioskDirectory, candidate);

            lblDerivedCountBadge.Text = string.Format("共 {0} 筆", summary.DerivedRules.Count);
            lstDerivedRules.BeginUpdate();
            lstDerivedRules.Items.Clear();
            for (int i = 0; i < summary.DerivedRules.Count; i++)
            {
                lstDerivedRules.Items.Add(summary.DerivedRules[i]);
            }
            lstDerivedRules.EndUpdate();

            lblManualCountBadge.Text = string.Format("{0} 筆", summary.ManualRules.Count);

            lstFinalRules.BeginUpdate();
            lstFinalRules.Items.Clear();
            for (int i = 0; i < summary.FinalMergedRules.Count; i++)
            {
                string rule = summary.FinalMergedRules[i];
                string srcLabel = summary.GetRuleSourceLabel(rule);
                string display = string.IsNullOrEmpty(srcLabel)
                    ? string.Format("{0}.  {1}", i + 1, rule)
                    : string.Format("{0}.  {1}   [{2}]", i + 1, rule, srcLabel);
                lstFinalRules.Items.Add(display);
            }
            lstFinalRules.EndUpdate();

            if (summary.ExceedsLimit)
            {
                lblFinalCountBadge.Text = string.Format("超過上限：{0} / {1} 筆（禁止套用）", summary.Count, summary.MaxLimit);
                lblFinalCountBadge.BackColor = ColDangerBg;
                lblFinalCountBadge.ForeColor = ColDanger;
            }
            else if (summary.HasInvalidRules)
            {
                lblFinalCountBadge.Text = string.Format("無效規則：{0} 筆（禁止套用）", summary.InvalidRules.Count);
                lblFinalCountBadge.BackColor = ColDangerBg;
                lblFinalCountBadge.ForeColor = ColDanger;
            }
            else
            {
                lblFinalCountBadge.Text = string.Format("共 {0} / {1} 筆", summary.Count, summary.MaxLimit);
                lblFinalCountBadge.BackColor = ColPrimarySoft;
                lblFinalCountBadge.ForeColor = ColPrimary;
            }
        }

        // =====================================================================
        // Enlarged On-Demand Modal Dialogs (~1.5x, WorkingArea-clamped for 1080p @ 150% DPI)
        // =====================================================================
        private Form CreateBaseModal(string title, int width, int height)
        {
            Form dlg = new Form();
            dlg.Text = title;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.AutoScaleDimensions = new SizeF(96F, 96F);
            dlg.AutoScaleMode = AutoScaleMode.Dpi;
            dlg.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
            dlg.BackColor = ColSurface;
            dlg.ForeColor = ColText;

            try
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int maxClientW = Math.Max(480, wa.Width - 48);
                int maxClientH = Math.Max(360, wa.Height - 72);
                width = Math.Min(width, maxClientW);
                height = Math.Min(height, maxClientH);
            }
            catch
            {
                // Keep requested size.
            }
            dlg.ClientSize = new Size(width, height);
            return dlg;
        }

        internal Form CreateApplyConfirmDialog(
            OperationalSituation sit,
            KioskSettings candidate,
            WhitelistSummary wlSummary,
            out Func<ApplyScopeChoice?> getChoice)
        {
            string sourceErr;
            bool sourceValid = HasValidSourceForCurrentMode(out sourceErr);
            bool wlValid = wlSummary != null && !wlSummary.ExceedsLimit && !wlSummary.HasInvalidRules;
            bool isSwitchOrImport = IsModeSwitchOrNewSource();

            bool allowA = false;
            bool allowB = false;
            bool allowC = false;
            bool allowD = false;
            string reasonA = null;
            string reasonB = null;
            string reasonC = null;
            string reasonD = null;

            string commonBlock = null;
            if (!sourceValid)
            {
                commonBlock = "缺少有效首頁來源";
            }
            else if (!wlValid)
            {
                commonBlock = wlSummary != null && wlSummary.ExceedsLimit ? "白名單超過 1000 筆上限" : "白名單含無效規則";
            }

            if (commonBlock != null)
            {
                reasonA = reasonB = reasonC = reasonD = commonBlock;
            }
            else if (sit == OperationalSituation.ManagedUnifiedValid)
            {
                if (isSwitchOrImport)
                {
                    allowA = false; reasonA = "切換模式或重匯來源須一併更新白名單";
                    allowB = false; reasonB = "切換模式或重匯來源須先更新首頁";
                    allowC = true;
                    allowD = true;
                }
                else
                {
                    allowA = true;
                    allowB = true;
                    allowC = true;
                    allowD = true;
                }
            }
            else if (sit == OperationalSituation.FreshBlankForFirstApply)
            {
                reasonA = "首次啟用或清空後須完整套用";
                reasonB = "首次啟用或清空後須完整套用";
                reasonC = "首次啟用或清空後須完整套用";
                allowD = true;
            }
            else if (sit == OperationalSituation.ProtectedOrUnavailable)
            {
                bool isManagedNonUnified =
                    _lastAccessQuery != null &&
                    _lastAccessQuery.Ok &&
                    _lastAccessQuery.CleanupSucceeded &&
                    !_lastAccessQuery.OutcomeIndeterminate &&
                    _lastAccessQuery.State == AssignedAccessState.ManagedByKioskSetup &&
                    !KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, GetLiveStartUriFromQuery(_lastAccessQuery));
                bool rootIsEmpty;
                bool rootHasAny;
                string rootErr;
                LauncherManager.InspectKioskDirectoryContent(_kioskDirectory, out rootIsEmpty, out rootHasAny, out rootErr);

                if (isManagedNonUnified && string.IsNullOrEmpty(rootErr) &&
                    ((_lastSettingsLoad != null && _lastSettingsLoad.IsValid) || rootIsEmpty))
                {
                    reasonA = reasonB = reasonC = "目前啟動入口不符合本版統一入口";
                    allowD = true;
                }
                else
                {
                    reasonA = reasonB = reasonC = reasonD = "目前系統狀態或權限不允許套用";
                }
            }
            else if (sit == OperationalSituation.UnenabledValidPreservedWithEntry)
            {
                reasonA = reasonB = reasonC = reasonD = "請由啟動視窗選擇重新啟用或清除重設";
            }
            else
            {
                reasonA = reasonB = reasonC = reasonD = "設定檔無法確認且仍有舊資料，請先清除重設";
            }

            Form dlg = CreateBaseModal(
                sit == OperationalSituation.ManagedUnifiedValid ? "套用圖書館專用模式設定" : "確認啟用圖書館專用模式",
                950,
                720);

            Panel pnlFoot = new Panel();
            pnlFoot.Dock = DockStyle.Bottom;
            pnlFoot.Height = 62;
            pnlFoot.BackColor = ColSubtleBg;
            pnlFoot.Padding = new Padding(22, 11, 22, 11);
            AddTopBorder(pnlFoot, ColBorder);

            Button btnOk = MakePrimaryButton("確認套用", 126, 40);
            btnOk.DialogResult = DialogResult.OK;
            btnOk.Dock = DockStyle.Right;

            Panel gap = new Panel();
            gap.Dock = DockStyle.Right;
            gap.Width = 12;

            Button btnCancel = MakeSecondaryButton("取消", 104, 40);
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Dock = DockStyle.Right;

            pnlFoot.Controls.Add(btnCancel);
            pnlFoot.Controls.Add(gap);
            pnlFoot.Controls.Add(btnOk);

            Panel pnlBody = new Panel();
            pnlBody.Dock = DockStyle.Fill;
            pnlBody.AutoScroll = true;
            pnlBody.Padding = new Padding(24, 18, 24, 14);

            int maxTextW = Math.Max(360, dlg.ClientSize.Width - 68);

            Label lblIntro = new Label();
            lblIntro.Dock = DockStyle.Top;
            lblIntro.AutoSize = true;
            lblIntro.MaximumSize = new Size(maxTextW, 0);
            lblIntro.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblIntro.Text = "請確認以下預計套用摘要並選擇操作項目（強烈建議操作前先完整登出 Kiosk 帳號，而非僅切換使用者）：";

            Panel sp1 = new Panel { Dock = DockStyle.Top, Height = 12 };

            Panel pnlSummary = new Panel();
            pnlSummary.Dock = DockStyle.Top;
            pnlSummary.AutoSize = true;
            pnlSummary.BackColor = ColSubtleBg;
            pnlSummary.Padding = new Padding(16, 12, 16, 12);
            AddBoxBorder(pnlSummary, ColBorder);

            string currentMode = KioskSettings.NormalizeHomepageMode(candidate.HomepageMode);
            string modeText;
            if (KioskSettings.IsWebsiteMode(currentMode))
            {
                modeText = _pendingWebsiteSource != null
                    ? string.Format("完整本地網站（待匯入新來源：{0} 檔）", _pendingWebsiteSource.FileCount)
                    : "完整本地網站（website\\index.html）";
            }
            else if (KioskSettings.IsCustomHtmlMode(currentMode))
            {
                modeText = !string.IsNullOrWhiteSpace(_pendingCustomHtmlPath)
                    ? ("自訂網頁 (HTML，待匯入：" + Path.GetFileName(_pendingCustomHtmlPath) + ")")
                    : "自訂網頁 (HTML，website\\index.html)";
            }
            else
            {
                modeText = string.Format("內建範本（{0} 個網站按鈕）", candidate.Entries.Count);
            }

            Label lblSum = new Label();
            lblSum.Dock = DockStyle.Top;
            lblSum.AutoSize = true;
            lblSum.MaximumSize = new Size(maxTextW - 36, 0);
            lblSum.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblSum.Text = string.Format(
                "• 候選首頁模式：{0}　｜　已儲存模式：{1}\r\n" +
                "• 預計套用的白名單必要規則：{2}（預計合計 {3} 筆）\r\n" +
                "• 開機登入名稱：{4}　｜　閒置自動重設：{5}　｜　顯示比例：{6}　｜　桌面捷徑：{7}",
                modeText,
                GetHomepageModeDisplayName(_persistedHomepageMode),
                wlSummary != null ? wlSummary.RequiredHomepageRule : "-",
                wlSummary != null ? wlSummary.Count : 0,
                candidate.DisplayName,
                candidate.IdleTimeoutMinutes > 0 ? (candidate.IdleTimeoutMinutes + " 分鐘") : "關閉",
                FormatScaleDisplay(candidate.EdgeScalePercent),
                candidate.CreateDesktopShortcut ? "建立" : "不建立");
            pnlSummary.Controls.Add(lblSum);

            Panel pnlChoices = new Panel();
            pnlChoices.Dock = DockStyle.Top;
            pnlChoices.AutoSize = true;
            pnlChoices.Padding = new Padding(0, 14, 0, 0);

            Label lblScopeTitle = new Label();
            lblScopeTitle.Text = "套用選項（四項常駐顯示，依目前狀態啟用或停用）：";
            lblScopeTitle.Dock = DockStyle.Top;
            lblScopeTitle.Height = 28;
            lblScopeTitle.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136);

            TableLayoutPanel tlpRadios = new TableLayoutPanel();
            tlpRadios.Dock = DockStyle.Top;
            tlpRadios.AutoSize = true;
            tlpRadios.ColumnCount = 2;
            tlpRadios.RowCount = 2;
            tlpRadios.Padding = new Padding(2, 4, 2, 4);
            tlpRadios.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tlpRadios.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tlpRadios.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tlpRadios.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            RadioButton rbHomepage = new RadioButton { Text = "A. 只更新首頁", AutoSize = true, Enabled = allowA, Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136) };
            RadioButton rbWhitelist = new RadioButton { Text = "B. 只更新白名單", AutoSize = true, Enabled = allowB, Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136) };
            RadioButton rbBoth = new RadioButton { Text = "C. 更新首頁與白名單", AutoSize = true, Enabled = allowC, Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136) };
            RadioButton rbFull = new RadioButton { Text = "D. 完整套用所有設定", AutoSize = true, Enabled = allowD, Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136) };

            Action<RadioButton, string, int, int> addOptionCell = delegate(RadioButton rb, string disabledReason, int col, int row)
            {
                Panel cell = new Panel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(6, 4, 8, 8) };
                rb.Dock = DockStyle.Top;
                cell.Controls.Add(rb);
                if (!rb.Enabled && !string.IsNullOrEmpty(disabledReason))
                {
                    Label lblWhy = new Label
                    {
                        Dock = DockStyle.Top,
                        AutoSize = true,
                        Padding = new Padding(22, 2, 0, 0),
                        ForeColor = ColDanger,
                        Font = new Font("Microsoft JhengHei UI", 9.25F, FontStyle.Regular, GraphicsUnit.Point, 136),
                        Text = "停用原因：" + disabledReason
                    };
                    cell.Controls.Add(lblWhy);
                    cell.Controls.SetChildIndex(lblWhy, 0);
                }
                tlpRadios.Controls.Add(cell, col, row);
            };

            addOptionCell(rbHomepage, reasonA, 0, 0);
            addOptionCell(rbWhitelist, reasonB, 1, 0);
            addOptionCell(rbBoth, reasonC, 0, 1);
            addOptionCell(rbFull, reasonD, 1, 1);

            // Wire mutual exclusivity explicitly because radios live inside separate cell panels
            RadioButton[] allRadios = new RadioButton[] { rbHomepage, rbWhitelist, rbBoth, rbFull };
            for (int i = 0; i < allRadios.Length; i++)
            {
                RadioButton current = allRadios[i];
                current.CheckedChanged += delegate
                {
                    if (!current.Checked) return;
                    for (int j = 0; j < allRadios.Length; j++)
                    {
                        if (allRadios[j] != current && allRadios[j].Checked)
                        {
                            allRadios[j].Checked = false;
                        }
                    }
                };
            }

            // Pre-select recommended legal option (normal: C; first/blank: D); if all disabled -> disable Confirm, NEVER fall back to D!
            bool anyEnabled = allowA || allowB || allowC || allowD;
            if (allowC) rbBoth.Checked = true;
            else if (allowD) rbFull.Checked = true;
            else if (allowA) rbHomepage.Checked = true;
            else if (allowB) rbWhitelist.Checked = true;
            btnOk.Enabled = anyEnabled;

            Panel pnlExplain = new Panel();
            pnlExplain.Dock = DockStyle.Top;
            pnlExplain.AutoSize = true;
            pnlExplain.MinimumSize = new Size(0, 108);
            pnlExplain.BackColor = anyEnabled ? ColPrimarySoft : ColDangerBg;
            pnlExplain.Padding = new Padding(16, 12, 16, 12);
            AddBoxBorder(pnlExplain, anyEnabled ? ColPrimary : ColDangerBorder);

            Label lblExplain = new Label();
            lblExplain.Dock = DockStyle.Top;
            lblExplain.AutoSize = true;
            lblExplain.MaximumSize = new Size(maxTextW - 36, 0);
            lblExplain.ForeColor = anyEnabled ? ColText : ColDanger;
            lblExplain.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            pnlExplain.Controls.Add(lblExplain);

            Action updateExplain = delegate
            {
                if (!anyEnabled)
                {
                    string extraErr = !sourceValid
                        ? ("\r\n詳細原因：" + sourceErr)
                        : (!wlValid && wlSummary != null ? ("\r\n詳細原因：" + wlSummary.ValidationError) : string.Empty);
                    lblExplain.Text = "目前沒有可執行的套用選項，已停用「確認套用」。請先補齊有效來源或修正白名單規則。" + extraErr;
                    btnOk.Enabled = false;
                    return;
                }

                btnOk.Enabled = (rbHomepage.Checked && allowA) ||
                                (rbWhitelist.Checked && allowB) ||
                                (rbBoth.Checked && allowC) ||
                                (rbFull.Checked && allowD);

                if (rbHomepage.Checked)
                {
                    lblExplain.Text =
                        "A. 只更新首頁：\r\n" +
                        "僅更新或確認 website\\index.html 並儲存設定檔，不修改系統白名單 (GPO) 亦不重寫 Assigned Access。\r\n" +
                        "注意：儲存目前表單的設定檔不代表開機登入名稱、縮放比例、閒置時間或桌面捷徑已套用至系統；若需生效請選 D。";
                }
                else if (rbWhitelist.Checked)
                {
                    lblExplain.Text =
                        "B. 只更新白名單：\r\n" +
                        "不修改首頁檔案、不重寫 Assigned Access，僅儲存設定檔並完整更新目標帳號的瀏覽器白名單 GPO 與 gpupdate。\r\n" +
                        "注意：開機登入名稱、縮放比例、閒置時間或桌面捷徑變更不會透過此選項生效；若需生效請選 D。";
                }
                else if (rbBoth.Checked)
                {
                    lblExplain.Text =
                        "C. 更新首頁與白名單（建議日常更新／切換模式）：\r\n" +
                        "先更新／置換首頁並儲存設定檔，再完整更新目標帳號的瀏覽器白名單 GPO（切換模式時會自動更換本機檔案／目錄規則），不重寫 Assigned Access。\r\n" +
                        "注意：開機登入名稱、縮放比例、閒置時間或桌面捷徑變更不會透過此選項生效；若需生效請選 D。";
                }
                else
                {
                    lblExplain.Text =
                        "D. 完整套用所有設定（唯一寫入 Assigned Access 途徑）：\r\n" +
                        "完整準備首頁（切換模式或重匯來源時完整置換；同模式無新來源時依規則保留）、套用 Windows Assigned Access（開機登入名稱、閒置時間、顯示比例）、寫入使用者 GPO 白名單、執行 gpupdate、儲存設定檔並依勾選建立桌面捷徑。";
                }
            };

            rbHomepage.CheckedChanged += delegate { if (rbHomepage.Checked) updateExplain(); };
            rbWhitelist.CheckedChanged += delegate { if (rbWhitelist.Checked) updateExplain(); };
            rbBoth.CheckedChanged += delegate { if (rbBoth.Checked) updateExplain(); };
            rbFull.CheckedChanged += delegate { if (rbFull.Checked) updateExplain(); };
            updateExplain();

            Panel spEx = new Panel { Dock = DockStyle.Top, Height = 10 };
            pnlChoices.Controls.Add(pnlExplain);
            pnlChoices.Controls.Add(spEx);
            pnlChoices.Controls.Add(tlpRadios);
            pnlChoices.Controls.Add(lblScopeTitle);

            pnlBody.Controls.Add(pnlChoices);
            pnlBody.Controls.Add(pnlSummary);
            pnlBody.Controls.Add(sp1);
            pnlBody.Controls.Add(lblIntro);

            dlg.Controls.Add(pnlBody);
            dlg.Controls.Add(pnlFoot);
            dlg.AcceptButton = anyEnabled ? btnOk : null;
            dlg.CancelButton = btnCancel;

            getChoice = delegate
            {
                if (rbHomepage.Checked && allowA) return ApplyScopeChoice.HomepageOnly;
                if (rbWhitelist.Checked && allowB) return ApplyScopeChoice.WhitelistOnly;
                if (rbBoth.Checked && allowC) return ApplyScopeChoice.HomepageAndWhitelist;
                if (rbFull.Checked && allowD) return ApplyScopeChoice.FullApply;
                return null;
            };
            return dlg;
        }

        private bool ShowApplyConfirmDialog(
            OperationalSituation sit,
            KioskSettings candidate,
            WhitelistSummary wlSummary,
            out ApplyScopeChoice choice)
        {
            choice = ApplyScopeChoice.FullApply;
            Func<ApplyScopeChoice?> getChoice;
            using (Form dlg = CreateApplyConfirmDialog(sit, candidate, wlSummary, out getChoice))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    ApplyScopeChoice? picked = getChoice();
                    if (picked.HasValue)
                    {
                        choice = picked.Value;
                        return true;
                    }
                }
                return false;
            }
        }

        internal Form CreateRemoveConfirmDialog(out CheckBox chkKeep)
        {
            Form dlg = CreateBaseModal("確認解除圖書館專用模式", 680, 370);

            Panel pnlFoot = new Panel();
            pnlFoot.Dock = DockStyle.Bottom;
            pnlFoot.Height = 62;
            pnlFoot.BackColor = ColSubtleBg;
            pnlFoot.Padding = new Padding(22, 11, 22, 11);
            AddTopBorder(pnlFoot, ColBorder);

            Button btnConfirm = new Button();
            btnConfirm.Text = "確認解除";
            btnConfirm.DialogResult = DialogResult.OK;
            btnConfirm.Dock = DockStyle.Right;
            btnConfirm.Size = new Size(124, 40);
            btnConfirm.BackColor = ColDanger;
            btnConfirm.ForeColor = Color.White;
            btnConfirm.FlatStyle = FlatStyle.Flat;
            btnConfirm.FlatAppearance.BorderSize = 0;
            btnConfirm.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136);

            Panel gap = new Panel();
            gap.Dock = DockStyle.Right;
            gap.Width = 12;

            Button btnCancel = MakeSecondaryButton("取消", 104, 40);
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Dock = DockStyle.Right;

            pnlFoot.Controls.Add(btnCancel);
            pnlFoot.Controls.Add(gap);
            pnlFoot.Controls.Add(btnConfirm);

            Panel pnlBody = new Panel();
            pnlBody.Dock = DockStyle.Fill;
            pnlBody.AutoScroll = true;
            pnlBody.Padding = new Padding(24, 20, 24, 16);

            int maxTextW = Math.Max(360, dlg.ClientSize.Width - 68);

            Label lblMsg = new Label();
            lblMsg.Dock = DockStyle.Top;
            lblMsg.AutoSize = true;
            lblMsg.MaximumSize = new Size(maxTextW, 0);
            lblMsg.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblMsg.Text = "解除後，這台電腦會恢復成一般的 Windows 登入畫面，學生開機不會再自動進入圖書館專用瀏覽器。";

            Panel sp = new Panel();
            sp.Dock = DockStyle.Top;
            sp.Height = 16;

            Panel pnlKeepBox = new Panel();
            pnlKeepBox.Dock = DockStyle.Top;
            pnlKeepBox.AutoSize = true;
            pnlKeepBox.BackColor = ColSubtleBg;
            pnlKeepBox.Padding = new Padding(18, 14, 18, 14);
            AddBoxBorder(pnlKeepBox, ColBorder);

            CheckBox cb = new CheckBox();
            cb.Text = "保留首頁與設定資料（建議）";
            cb.Checked = true;
            cb.Dock = DockStyle.Top;
            cb.Height = 32;
            cb.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            Label lblKeepHint = new Label();
            lblKeepHint.Dock = DockStyle.Top;
            lblKeepHint.AutoSize = true;
            lblKeepHint.MaximumSize = new Size(maxTextW - 44, 0);
            lblKeepHint.Padding = new Padding(24, 6, 0, 0);
            lblKeepHint.ForeColor = ColSecondary;
            lblKeepHint.Font = new Font("Microsoft JhengHei UI", 10.5F);
            lblKeepHint.Text = "會保留首頁檔案、網站按鈕、白名單與桌面捷徑，之後隨時可重新啟用。";

            cb.CheckedChanged += delegate
            {
                if (cb.Checked)
                {
                    lblKeepHint.Text = "會保留首頁檔案／完整網站資料夾（website）、設定檔與桌面捷徑，之後隨時可重新啟用。";
                    lblKeepHint.ForeColor = ColSecondary;
                }
                else
                {
                    lblKeepHint.Text = "解除成功後，將刪除設定檔 settings.json、整個 website 網站資料夾（包含教師自行放入的子頁、PDF 與影片）、空白根資料夾及本工具建立的桌面捷徑（不會刪除根目錄其他無關檔案）。";
                    lblKeepHint.ForeColor = ColDanger;
                }
            };

            pnlKeepBox.Controls.Add(lblKeepHint);
            pnlKeepBox.Controls.Add(cb);

            pnlBody.Controls.Add(pnlKeepBox);
            pnlBody.Controls.Add(sp);
            pnlBody.Controls.Add(lblMsg);

            dlg.Controls.Add(pnlBody);
            dlg.Controls.Add(pnlFoot);
            dlg.CancelButton = btnCancel;
            chkKeep = cb;
            return dlg;
        }

        private bool ShowRemoveConfirmDialog(out bool keepData)
        {
            keepData = true;
            CheckBox chkKeep;
            using (Form dlg = CreateRemoveConfirmDialog(out chkKeep))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    keepData = chkKeep.Checked;
                    return true;
                }
                return false;
            }
        }

        internal Form CreateEntryEditDialog(LauncherEntry existing, out Func<LauncherEntry> getResult)
        {
            Form dlg = CreateBaseModal(existing == null ? "新增網站按鈕" : "編輯網站按鈕", 915, 650);

            Panel pnlFoot = new Panel();
            pnlFoot.Dock = DockStyle.Bottom;
            pnlFoot.Height = 62;
            pnlFoot.BackColor = ColSubtleBg;
            pnlFoot.Padding = new Padding(22, 11, 22, 11);
            AddTopBorder(pnlFoot, ColBorder);

            Button bOk = MakePrimaryButton("確定", 116, 40);
            bOk.Dock = DockStyle.Right;
            Panel gap = new Panel { Dock = DockStyle.Right, Width = 12 };
            Button bCancel = MakeSecondaryButton("取消", 104, 40);
            bCancel.DialogResult = DialogResult.Cancel;
            bCancel.Dock = DockStyle.Right;
            pnlFoot.Controls.Add(bCancel);
            pnlFoot.Controls.Add(gap);
            pnlFoot.Controls.Add(bOk);

            Panel pnlBody = new Panel();
            pnlBody.Dock = DockStyle.Fill;
            pnlBody.AutoScroll = true;
            pnlBody.Padding = new Padding(24, 20, 24, 16);

            int maxTextW = Math.Max(360, dlg.ClientSize.Width - 88);

            TableLayoutPanel tlp = new TableLayoutPanel();
            tlp.Dock = DockStyle.Top;
            tlp.AutoSize = true;
            tlp.ColumnCount = 1;
            tlp.RowCount = 4;
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            TextBox tName;
            TextBox tUrl;
            Panel fldName = CreateCrispLabeledInput("網站名稱", out tName, new Padding(0, 0, 0, 14));
            fldName.Height = 66;
            Panel fldUrl = CreateCrispLabeledInput("網站網址（http:// 或 https://）", out tUrl, new Padding(0, 0, 0, 18));
            fldUrl.Height = 66;
            tlp.Controls.Add(fldName, 0, 0);
            tlp.Controls.Add(fldUrl, 0, 1);
            tName.Text = existing == null ? string.Empty : existing.Name;
            tUrl.Text = existing == null ? "https://" : existing.Url;

            // Button Icon card: responsive two-row layout using full dialog width
            Panel cardIcon = CreateCardPanel(new Padding(18, 14, 18, 16));
            cardIcon.Margin = new Padding(0, 0, 0, 18);

            Label lblIconTitle = new Label();
            lblIconTitle.Text = "按鈕圖示";
            lblIconTitle.Dock = DockStyle.Top;
            lblIconTitle.Height = 28;
            lblIconTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            Label lblIconHelp = new Label();
            lblIconHelp.Text = "顯示在學生首頁網站按鈕上的小圖片，可選擇內建圖示或本機圖片：";
            lblIconHelp.Dock = DockStyle.Top;
            lblIconHelp.AutoSize = true;
            lblIconHelp.MaximumSize = new Size(maxTextW, 0);
            lblIconHelp.Padding = new Padding(0, 2, 0, 10);
            lblIconHelp.ForeColor = ColSecondary;
            lblIconHelp.Font = new Font("Microsoft JhengHei UI", 10.5F);

            bool hasCustomIcon = existing != null && !string.IsNullOrWhiteSpace(existing.IconImageDataUri);
            string customIconDataUri = hasCustomIcon ? existing.IconImageDataUri : string.Empty;

            // Row A: Built-in icon radio + wide dropdown
            TableLayoutPanel rowBuiltIn = new TableLayoutPanel();
            rowBuiltIn.Dock = DockStyle.Top;
            rowBuiltIn.Height = 46;
            rowBuiltIn.ColumnCount = 2;
            rowBuiltIn.RowCount = 1;
            rowBuiltIn.Padding = new Padding(0, 4, 0, 4);
            rowBuiltIn.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180F));
            rowBuiltIn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rowBuiltIn.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            RadioButton rbBuiltIn = new RadioButton
            {
                Text = "使用內建圖示",
                Checked = !hasCustomIcon,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136)
            };
            ComboBox cIcon = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Left,
                Width = 340,
                Margin = new Padding(6, 4, 0, 0),
                Font = new Font("Microsoft JhengHei UI", 11F)
            };
            string[] iconKeys = LauncherManager.GetIconKeys();
            int selectedIcon = 0;
            for (int i = 0; i < iconKeys.Length; i++)
            {
                cIcon.Items.Add(LauncherManager.GetIconDisplayName(iconKeys[i]));
                if (existing != null && string.Equals(existing.IconKey, iconKeys[i], StringComparison.OrdinalIgnoreCase))
                {
                    selectedIcon = i;
                }
            }
            cIcon.SelectedIndex = selectedIcon;
            rowBuiltIn.Controls.Add(rbBuiltIn, 0, 0);
            rowBuiltIn.Controls.Add(cIcon, 1, 0);

            // Row B: Custom image radio + pick button + full-width status label
            TableLayoutPanel rowCustom = new TableLayoutPanel();
            rowCustom.Dock = DockStyle.Top;
            rowCustom.Height = 50;
            rowCustom.ColumnCount = 3;
            rowCustom.RowCount = 1;
            rowCustom.Padding = new Padding(0, 6, 0, 4);
            rowCustom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180F));
            rowCustom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 146F));
            rowCustom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rowCustom.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            RadioButton rbCustomImg = new RadioButton
            {
                Text = "使用自訂圖片",
                Checked = hasCustomIcon,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136)
            };
            Button bPickIcon = MakeSecondaryButton("選擇圖片...", 128, 36);
            bPickIcon.Margin = new Padding(6, 2, 10, 0);
            Label lIconStatus = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                ForeColor = ColSecondary,
                Font = new Font("Microsoft JhengHei UI", 10.5F),
                Text = DescribeDataUri(customIconDataUri, "尚未選擇圖片")
            };
            rowCustom.Controls.Add(rbCustomImg, 0, 0);
            rowCustom.Controls.Add(bPickIcon, 1, 0);
            rowCustom.Controls.Add(lIconStatus, 2, 0);

            Action syncIconMode = delegate
            {
                bool useCustom = rbCustomImg.Checked;
                cIcon.Enabled = !useCustom;
                bPickIcon.Enabled = useCustom;
                lIconStatus.ForeColor = useCustom ? ColPrimary : ColMuted;
            };
            rbBuiltIn.CheckedChanged += delegate
            {
                if (rbBuiltIn.Checked)
                {
                    if (rbCustomImg.Checked) rbCustomImg.Checked = false;
                    syncIconMode();
                }
            };
            rbCustomImg.CheckedChanged += delegate
            {
                if (rbCustomImg.Checked)
                {
                    if (rbBuiltIn.Checked) rbBuiltIn.Checked = false;
                    syncIconMode();
                }
            };
            bPickIcon.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "選擇按鈕圖示圖片";
                    ofd.Filter = "圖片檔案 (*.png;*.jpg;*.jpeg;*.gif;*.webp;*.svg;*.bmp)|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.svg;*.bmp";
                    if (ofd.ShowDialog(dlg) == DialogResult.OK)
                    {
                        try
                        {
                            customIconDataUri = LauncherManager.EncodeImageFileToDataUri(ofd.FileName);
                            lIconStatus.Text = Path.GetFileName(ofd.FileName) + "（" + DescribeDataUri(customIconDataUri, "") + "）";
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(dlg, ex.Message, "圖片錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            };
            syncIconMode();

            cardIcon.Controls.Add(rowCustom);
            cardIcon.Controls.Add(rowBuiltIn);
            cardIcon.Controls.Add(lblIconHelp);
            cardIcon.Controls.Add(lblIconTitle);
            tlp.Controls.Add(cardIcon, 0, 2);

            // Button Color card
            Panel cardColor = CreateCardPanel(new Padding(18, 12, 18, 12));
            TableLayoutPanel rowColor = new TableLayoutPanel();
            rowColor.Dock = DockStyle.Top;
            rowColor.Height = 42;
            rowColor.ColumnCount = 2;
            rowColor.RowCount = 1;
            rowColor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180F));
            rowColor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rowColor.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Label lColor = new Label
            {
                Text = "按鈕配色",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136)
            };
            ComboBox cColor = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Left,
                Width = 340,
                Margin = new Padding(6, 5, 0, 0),
                Font = new Font("Microsoft JhengHei UI", 11F)
            };
            string[] colorKeys = LauncherManager.GetColorKeys();
            int selectedColor = 0;
            for (int i = 0; i < colorKeys.Length; i++)
            {
                cColor.Items.Add(LauncherManager.GetColorDisplayName(colorKeys[i]));
                if (existing != null && string.Equals(existing.ColorKey, colorKeys[i], StringComparison.OrdinalIgnoreCase))
                {
                    selectedColor = i;
                }
            }
            cColor.SelectedIndex = selectedColor;
            rowColor.Controls.Add(lColor, 0, 0);
            rowColor.Controls.Add(cColor, 1, 0);
            cardColor.Controls.Add(rowColor);
            tlp.Controls.Add(cardColor, 0, 3);

            LauncherEntry resultEntry = null;
            bOk.Click += delegate
            {
                string name = (tName.Text ?? string.Empty).Trim();
                string url = (tUrl.Text ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    MessageBox.Show(dlg, "請輸入網站名稱。", "欄位缺漏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!LauncherManager.IsSafeHttpUrl(url))
                {
                    MessageBox.Show(dlg, "請輸入有效的 http:// 或 https:// 網址。", "網址格式錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (rbCustomImg.Checked && string.IsNullOrWhiteSpace(customIconDataUri))
                {
                    MessageBox.Show(dlg, "已選擇「使用自訂圖片」，請先點選「選擇圖片...」載入圖示，或改選「使用內建圖示」。", "尚未選擇圖片",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                resultEntry = new LauncherEntry();
                resultEntry.Name = name;
                resultEntry.Url = url;
                resultEntry.IconKey = iconKeys[cIcon.SelectedIndex];
                resultEntry.ColorKey = colorKeys[cColor.SelectedIndex];
                resultEntry.IconImageDataUri = rbCustomImg.Checked ? customIconDataUri : string.Empty;
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            };

            pnlBody.Controls.Add(tlp);
            dlg.Controls.Add(pnlBody);
            dlg.Controls.Add(pnlFoot);
            dlg.AcceptButton = bOk;
            dlg.CancelButton = bCancel;

            getResult = delegate { return resultEntry; };
            return dlg;
        }

        private LauncherEntry ShowEntryEditDialog(LauncherEntry existing)
        {
            Func<LauncherEntry> getResult;
            using (Form dlg = CreateEntryEditDialog(existing, out getResult))
            {
                return dlg.ShowDialog(this) == DialogResult.OK ? getResult() : null;
            }
        }

        internal Form CreateWhitelistHelpDialog()
        {
            Form dlg = CreateBaseModal("白名單網址填寫範例", 1120, 650);

            Panel pnlFoot = new Panel();
            pnlFoot.Dock = DockStyle.Bottom;
            pnlFoot.Height = 60;
            pnlFoot.BackColor = ColSubtleBg;
            pnlFoot.Padding = new Padding(22, 10, 22, 10);
            AddTopBorder(pnlFoot, ColBorder);
            Button btnOk = MakePrimaryButton("我知道了", 120, 40);
            btnOk.DialogResult = DialogResult.OK;
            btnOk.Dock = DockStyle.Right;
            pnlFoot.Controls.Add(btnOk);

            Panel pnlBody = new Panel();
            pnlBody.Dock = DockStyle.Fill;
            pnlBody.Padding = new Padding(24, 18, 24, 16);

            Label lblIntro = new Label();
            lblIntro.Dock = DockStyle.Top;
            lblIntro.Height = 34;
            lblIntro.ForeColor = ColSecondary;
            lblIntro.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblIntro.Text = "每一行填寫一個允許學生瀏覽的網址，常見寫法與實際開放範圍如下：";

            Panel pnlWarn = new Panel();
            pnlWarn.Dock = DockStyle.Bottom;
            pnlWarn.AutoSize = true;
            pnlWarn.BackColor = ColWarnBg;
            pnlWarn.Padding = new Padding(16, 12, 16, 12);
            AddBoxBorder(pnlWarn, ColWarnBorder);
            Label lblWarn = new Label();
            lblWarn.Dock = DockStyle.Top;
            lblWarn.AutoSize = true;
            lblWarn.MaximumSize = new Size(Math.Max(360, dlg.ClientSize.Width - 88), 0);
            lblWarn.ForeColor = ColWarn;
            lblWarn.Font = new Font("Microsoft JhengHei UI", 10.5F);
            lblWarn.Text = "提醒：手動輸入與 TXT 匯入僅允許明確的 http:// 或 https:// 外部規則（拒絕無協定網域、*、https://*、file:、about:、ftp: 等）。本機首頁／網站目錄規則由系統依模式自動管理，無須亦不可手動填寫。白名單主要限制網頁導覽，非封包防火牆。";
            pnlWarn.Controls.Add(lblWarn);

            Panel sp = new Panel { Dock = DockStyle.Bottom, Height = 14 };

            ListView lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.GridLines = true;
            lv.BorderStyle = BorderStyle.FixedSingle;
            lv.SmallImageList = this.rowHeightImageList;
            lv.Font = new Font("Microsoft JhengHei UI", 11F);
            lv.Columns.Add("填寫範例", 360);
            lv.Columns.Add("實際開放範圍", 680);

            string[][] examples = WhitelistManager.GetRuleExamples(
                KioskAccess.GetHomepageFileUri(_kioskDirectory),
                KioskAccess.GetWebsiteDirectoryUri(_kioskDirectory));
            for (int i = 0; i < examples.Length; i++)
            {
                ListViewItem item = new ListViewItem(examples[i][0]);
                item.SubItems.Add(examples[i][1]);
                lv.Items.Add(item);
            }

            Action resizeHelpColumns = delegate
            {
                int avail = lv.ClientSize.Width - 6;
                if (avail <= 0) return;
                int col0 = Math.Max(300, Math.Min(420, (int)(avail * 0.35)));
                int col1 = Math.Max(420, avail - col0);
                lv.Columns[0].Width = col0;
                lv.Columns[1].Width = col1;
            };
            lv.SizeChanged += delegate { resizeHelpColumns(); };
            dlg.Shown += delegate { resizeHelpColumns(); };

            pnlBody.Controls.Add(lv);
            pnlBody.Controls.Add(sp);
            pnlBody.Controls.Add(pnlWarn);
            pnlBody.Controls.Add(lblIntro);

            dlg.Controls.Add(pnlBody);
            dlg.Controls.Add(pnlFoot);
            dlg.AcceptButton = btnOk;
            dlg.CancelButton = btnOk;
            return dlg;
        }

        private void ShowWhitelistHelpDialog()
        {
            if (_isBusy) return;
            using (Form dlg = CreateWhitelistHelpDialog())
            {
                dlg.ShowDialog(this);
            }
        }

        internal Form CreateDiagnosticsDialog(int initialTabIndex)
        {
            Form dlg = CreateBaseModal("系統診斷與技術資訊", 1140, 760);
            string diagSummaryText = BuildDiagnosticsPlainText();

            Panel pnlFoot = new Panel();
            pnlFoot.Dock = DockStyle.Bottom;
            pnlFoot.Height = 60;
            pnlFoot.BackColor = ColSubtleBg;
            pnlFoot.Padding = new Padding(22, 10, 22, 10);
            AddTopBorder(pnlFoot, ColBorder);

            Button btnCopy = MakeSecondaryButton("複製診斷摘要", 142, 40);
            btnCopy.Dock = DockStyle.Left;
            btnCopy.Click += delegate
            {
                try
                {
                    Clipboard.SetText(diagSummaryText);
                    MessageBox.Show(dlg, "已複製診斷摘要至剪貼簿。", "已複製", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(dlg, "複製失敗：" + ex.Message, "剪貼簿錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            Button btnClose = MakePrimaryButton("關閉", 104, 40);
            btnClose.DialogResult = DialogResult.OK;
            btnClose.Dock = DockStyle.Right;

            pnlFoot.Controls.Add(btnCopy);
            pnlFoot.Controls.Add(btnClose);

            TabControl tc = new TabControl();
            tc.Dock = DockStyle.Fill;
            tc.Padding = new Point(16, 8);
            tc.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);

            TabPage tpEnv = new TabPage("本機環境與帳號") { Padding = new Padding(16), BackColor = ColSurface };
            TextBox txtEnv = CreateReadOnlyMonoBox(BuildDiagnosticsEnvText(), true);
            tpEnv.Controls.Add(txtEnv);

            TabPage tpPol = new TabPage("GPO 原則與啟動參數") { Padding = new Padding(16), BackColor = ColSurface };
            TextBox txtPol = CreateReadOnlyMonoBox(BuildDiagnosticsPolicyText(), true);
            tpPol.Controls.Add(txtPol);

            TabPage tpXml = new TabPage("Assigned Access XML") { Padding = new Padding(16), BackColor = ColSurface };
            string xmlText = (_lastAccessQuery != null && !string.IsNullOrWhiteSpace(_lastAccessQuery.ConfigurationXml))
                ? _lastAccessQuery.ConfigurationXml
                : "（目前無已套用或尚未查詢 Assigned Access XML）";
            TextBox txtXml = CreateReadOnlyMonoBox(xmlText, false);
            tpXml.Controls.Add(txtXml);

            tc.TabPages.Add(tpEnv);
            tc.TabPages.Add(tpPol);
            tc.TabPages.Add(tpXml);
            if (initialTabIndex >= 0 && initialTabIndex < tc.TabPages.Count)
            {
                tc.SelectedIndex = initialTabIndex;
            }

            dlg.Controls.Add(tc);
            dlg.Controls.Add(pnlFoot);
            dlg.CancelButton = btnClose;
            dlg.Shown += delegate
            {
                txtEnv.SelectionLength = 0;
                txtPol.SelectionLength = 0;
                txtXml.SelectionLength = 0;
            };
            return dlg;
        }

        private void ShowDiagnosticsDialog(int initialTabIndex)
        {
            if (_isBusy) return;
            using (Form dlg = CreateDiagnosticsDialog(initialTabIndex))
            {
                dlg.ShowDialog(this);
            }
        }

        private string BuildDiagnosticsEnvText()
        {
            KioskSettings candidate = BuildCandidateSettingsSnapshot();
            string candidateMode = KioskSettings.NormalizeHomepageMode(candidate.HomepageMode);
            string candidateStartUri = KioskAccess.GetHomepageFileUri(_kioskDirectory);
            string candidateReqRule = KioskAccess.GetRequiredAllowlistRule(_kioskDirectory, candidateMode);
            bool hasValidPersisted = _lastSettingsLoad != null && _lastSettingsLoad.IsValid;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("作業系統版本： " + _winInfo.FormatSummary() + " (" + _winInfo.SupportNote + ")");
            sb.AppendLine("OS Raw：       " + Environment.OSVersion.VersionString);
            sb.AppendLine("執行環境：     64-bit=" + Environment.Is64BitProcess + " | .NET Runtime=" + Environment.Version);
            sb.AppendLine("系統管理員：   " + (_isAdmin ? "是" : "否"));
            sb.AppendLine("系統磁碟根：   " + KioskAccess.GetSystemDriveRoot());
            sb.AppendLine("Edge 路徑：    " + (KioskAccess.FindEdgeExecutablePath() ?? "<找不到>"));
            sb.AppendLine("Kiosk 目錄：   " + _kioskDirectory + " (存在=" + Directory.Exists(_kioskDirectory) + ")");
            sb.AppendLine("統一入口存在： website\\index.html=" + LauncherManager.HasValidWebsiteEntry(_kioskDirectory));
            sb.AppendLine("設定檔有效性： " + (_lastSettingsLoad == null ? "未檢查" : _lastSettingsLoad.Status.ToString()) +
                (hasValidPersisted ? ("（已儲存模式=" + _persistedHomepageMode + "）") :
                (_lastSettingsLoad != null && !string.IsNullOrEmpty(_lastSettingsLoad.Error) ? ("（" + _lastSettingsLoad.Error + "）") : "（無有效已儲存模式）")));
            sb.AppendLine("UI 候選模式：  " + candidateMode + "（尚未套用前不等於系統實況）");
            sb.AppendLine("統一啟動 URI： " + candidateStartUri);
            sb.AppendLine("候選必要白名單：" + candidateReqRule);
            if (_pendingWebsiteSource != null)
            {
                sb.AppendLine("待套用網站來源：" + _pendingWebsiteSource.SourceKind + " -> " + _pendingWebsiteSource.SourcePath);
            }
            if (!string.IsNullOrWhiteSpace(_pendingCustomHtmlPath))
            {
                sb.AppendLine("待套用自訂HTML：" + _pendingCustomHtmlPath);
            }
            sb.AppendLine();
            sb.AppendLine("[Assigned Access 實際查詢]");
            if (_lastAccessQuery == null)
            {
                sb.AppendLine("尚未查詢（需以系統管理員身分執行）。");
            }
            else
            {
                sb.AppendLine("Ok：           " + _lastAccessQuery.Ok);
                sb.AppendLine("State：        " + _lastAccessQuery.State);
                sb.AppendLine("DisplayName：  " + (_lastAccessQuery.DisplayName ?? "-"));
                sb.AppendLine("KioskAccount： " + (_lastAccessQuery.KioskAccount ?? "-"));
                sb.AppendLine("KioskSid：     " + (_lastAccessQuery.KioskSid ?? "-"));
                sb.AppendLine("ResolvedFrom： " + (_lastAccessQuery.ResolvedFrom ?? "-"));
                if (_lastAccessQuery.State == AssignedAccessState.ManagedByKioskSetup)
                {
                    string liveStart = GetLiveStartUriFromQuery(_lastAccessQuery);
                    string liveReq = GetLiveRequiredAllowlistRuleFromQuery(_lastAccessQuery);
                    sb.AppendLine("實際啟動 URI： " + (string.IsNullOrWhiteSpace(liveStart) ? "<無法解析（需檢核）>" : liveStart));
                    sb.AppendLine("符合統一入口： " + KioskAccess.IsOfficialUnifiedStartUri(_kioskDirectory, liveStart));
                    sb.AppendLine("現行必要規則： " + (string.IsNullOrWhiteSpace(liveReq) ? "<無法確認（啟動入口不符或已儲存模式無效）>" : liveReq));
                }
                if (!string.IsNullOrWhiteSpace(_lastAccessQuery.LegacyKioskModeApp))
                {
                    sb.AppendLine("KioskModeApp： " + _lastAccessQuery.LegacyKioskModeApp);
                }
                if (!string.IsNullOrWhiteSpace(_lastAccessQuery.Error))
                {
                    sb.AppendLine("Error：        " + _lastAccessQuery.Error);
                }
                if (!string.IsNullOrWhiteSpace(_lastAccessQuery.Diagnostics))
                {
                    sb.AppendLine("Diagnostics：  " + _lastAccessQuery.Diagnostics);
                }
                sb.AppendLine("CleanupOk：    " + _lastAccessQuery.CleanupSucceeded);
                if (!string.IsNullOrWhiteSpace(_lastAccessQuery.CleanupError))
                {
                    sb.AppendLine("CleanupError： " + _lastAccessQuery.CleanupError);
                }
            }
            return sb.ToString();
        }

        private string BuildDiagnosticsPolicyText()
        {
            KioskSettings candidate = BuildCandidateSettingsSnapshot();
            string candidateMode = KioskSettings.NormalizeHomepageMode(candidate.HomepageMode);
            string candidateUri = KioskAccess.GetHomepageFileUri(_kioskDirectory);
            string candidateReqRule = KioskAccess.GetRequiredAllowlistRule(_kioskDirectory, candidateMode);
            string previewArgs = KioskAccess.BuildEdgeArguments(candidateUri, candidate.IdleTimeoutMinutes, candidate.EdgeScalePercent);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[目前表單候選設定（尚未套用前不等於系統實況）]");
            sb.AppendLine("候選首頁模式： " + candidateMode);
            sb.AppendLine("候選必要白名單：" + candidateReqRule);
            sb.AppendLine("預計 Edge 參數：" + previewArgs);
            sb.AppendLine();

            if (_lastAccessQuery != null && !string.IsNullOrWhiteSpace(_lastAccessQuery.ConfigurationXml))
            {
                string liveArgs = KioskAccess.ExtractEdgeArgumentsFromXml(_lastAccessQuery.ConfigurationXml);
                string liveStart = KioskAccess.ExtractKioskStartUrlFromArguments(liveArgs);
                string liveReq = KioskAccess.DeriveRequiredAllowlistRuleForStartUri(_kioskDirectory, liveStart, _persistedHomepageMode);
                sb.AppendLine("[目前系統已套用的 Edge 啟動參數（實際讀回）]");
                sb.AppendLine("實際參數：     " + (liveArgs ?? "-"));
                sb.AppendLine("實際啟動 URI： " + (string.IsNullOrWhiteSpace(liveStart) ? "<無法解析（需檢核）>" : liveStart));
                sb.AppendLine("已儲存模式：   " + (string.IsNullOrEmpty(_persistedHomepageMode) ? "<無法確認>" : _persistedHomepageMode));
                sb.AppendLine("現行必要規則： " + (string.IsNullOrWhiteSpace(liveReq) ? "<無法確認（啟動入口不符或已儲存模式無效）>" : liveReq));
                sb.AppendLine();
            }

            sb.AppendLine("[整機空白 URLBlocklist 預檢狀態]");
            sb.AppendLine(@"路徑：HKLM\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist");
            if (_lastPreflightCheck == null)
            {
                sb.AppendLine("狀態：未檢查或讀取失敗");
            }
            else
            {
                sb.AppendLine(string.Format("狀態：{0}（Values={1}, SubKeys={2}）",
                    _lastPreflightCheck.State, _lastPreflightCheck.ValueCount, _lastPreflightCheck.SubKeyCount));
            }
            sb.AppendLine();

            sb.AppendLine("[目標使用者專用本機 GPO]");
            if (!string.IsNullOrEmpty(_lastGpoError))
            {
                sb.AppendLine("讀取失敗：" + _lastGpoError);
            }
            else if (_lastGpoSnapshot == null)
            {
                sb.AppendLine("尚未讀取（未啟用、未確認 SID 或非管理員模式）。");
            }
            else
            {
                sb.AppendLine("GpoDisplayName： " + (_lastGpoSnapshot.GpoDisplayName ?? "-"));
                sb.AppendLine("GpoFileSysPath： " + (_lastGpoSnapshot.GpoUserFileSysPath ?? "-"));
                sb.AppendLine("KioskAddressBarEditingEnabled： " +
                    (_lastGpoSnapshot.HasKioskAddressBarEditingEnabled ? _lastGpoSnapshot.KioskAddressBarEditingEnabled.ToString() : "<未設定>"));
                sb.AppendLine("URLBlocklist：   " + _lastGpoSnapshot.UrlBlocklist.Count + " 筆");
                for (int i = 0; i < _lastGpoSnapshot.UrlBlocklist.Count; i++)
                {
                    sb.AppendLine("  " + _lastGpoSnapshot.UrlBlocklist[i].Key + " = " + _lastGpoSnapshot.UrlBlocklist[i].Value);
                }
                sb.AppendLine("URLAllowlist：   " + _lastGpoSnapshot.UrlAllowlist.Count + " 筆");
                for (int i = 0; i < _lastGpoSnapshot.UrlAllowlist.Count; i++)
                {
                    sb.AppendLine("  " + _lastGpoSnapshot.UrlAllowlist[i].Key + " = " + _lastGpoSnapshot.UrlAllowlist[i].Value);
                }
                sb.AppendLine("其他使用者政策： " + (_lastGpoSnapshot.HasOtherPolicies ? ("有（" + _lastGpoSnapshot.OtherPolicyPaths.Count + " 筆）") : "無"));
            }
            return sb.ToString();
        }

        private string BuildDiagnosticsPlainText()
        {
            return BuildDiagnosticsEnvText() + Environment.NewLine + BuildDiagnosticsPolicyText();
        }

        internal Form CreateLogsDialog()
        {
            Form dlg = CreateBaseModal("操作紀錄", 1080, 700);

            Panel pnlFoot = new Panel();
            pnlFoot.Dock = DockStyle.Bottom;
            pnlFoot.Height = 60;
            pnlFoot.BackColor = ColSubtleBg;
            pnlFoot.Padding = new Padding(22, 10, 22, 10);
            AddTopBorder(pnlFoot, ColBorder);

            TextBox txt = CreateReadOnlyMonoBox(string.Join(Environment.NewLine, _operationLogs.ToArray()), true);

            Button btnCopy = MakeSecondaryButton("複製紀錄", 112, 40);
            btnCopy.Dock = DockStyle.Left;
            btnCopy.Click += delegate
            {
                try
                {
                    Clipboard.SetText(txt.Text);
                    MessageBox.Show(dlg, "已複製操作紀錄至剪貼簿。", "已複製", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch { }
            };

            Panel gap = new Panel { Dock = DockStyle.Left, Width = 10 };

            Button btnClear = MakeSecondaryButton("清空", 84, 40);
            btnClear.Dock = DockStyle.Left;
            btnClear.ForeColor = ColDanger;
            btnClear.Click += delegate
            {
                _operationLogs.Clear();
                txt.Text = string.Empty;
                btnOpenLogs.Text = "操作紀錄 (0)";
            };

            Button btnClose = MakePrimaryButton("關閉", 104, 40);
            btnClose.DialogResult = DialogResult.OK;
            btnClose.Dock = DockStyle.Right;

            pnlFoot.Controls.Add(btnClear);
            pnlFoot.Controls.Add(gap);
            pnlFoot.Controls.Add(btnCopy);
            pnlFoot.Controls.Add(btnClose);

            Panel pnlBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18) };
            pnlBody.Controls.Add(txt);

            dlg.Controls.Add(pnlBody);
            dlg.Controls.Add(pnlFoot);
            dlg.CancelButton = btnClose;
            dlg.Shown += delegate
            {
                txt.SelectionStart = txt.TextLength;
                txt.SelectionLength = 0;
                txt.ScrollToCaret();
            };
            return dlg;
        }

        private void ShowLogsDialog()
        {
            using (Form dlg = CreateLogsDialog())
            {
                dlg.ShowDialog(this);
            }
        }

        private void ShowAiPromptDialog()
        {
            if (_isBusy) return;
            using (Form dlg = CreateBaseModal("AI 首頁生成提示稿內容", 1020, 660))
            {
                Panel pnlFoot = new Panel();
                pnlFoot.Dock = DockStyle.Bottom;
                pnlFoot.Height = 60;
                pnlFoot.BackColor = ColSubtleBg;
                pnlFoot.Padding = new Padding(22, 10, 22, 10);
                AddTopBorder(pnlFoot, ColBorder);

                Button btnCopy = MakePrimaryButton("複製全部內容", 142, 40);
                btnCopy.Dock = DockStyle.Right;
                btnCopy.Click += delegate { CopyAiPromptToClipboard(); };

                Panel gap = new Panel { Dock = DockStyle.Right, Width = 12 };

                Button btnExport = MakeSecondaryButton("匯出 .txt", 112, 40);
                btnExport.Dock = DockStyle.Right;
                btnExport.Click += delegate { ExportAiPromptToFile(); };

                pnlFoot.Controls.Add(btnExport);
                pnlFoot.Controls.Add(gap);
                pnlFoot.Controls.Add(btnCopy);

                Panel pnlBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20) };
                TextBox txt = CreateReadOnlyMonoBox(LauncherManager.GetEmbeddedAiPromptText(), true);
                pnlBody.Controls.Add(txt);

                dlg.Controls.Add(pnlBody);
                dlg.Controls.Add(pnlFoot);
                dlg.Shown += delegate { txt.SelectionLength = 0; };
                dlg.ShowDialog(this);
            }
        }

        private bool ShowCustomHtmlImportConfirmDialog(HtmlImportAnalysis analysis, out List<string> confirmedRules)
        {
            return ShowCustomHtmlImportConfirmDialog(analysis, false, out confirmedRules);
        }

        private bool ShowCustomHtmlImportConfirmDialog(HtmlImportAnalysis analysis, bool isWebsiteEntry, out List<string> confirmedRules)
        {
            confirmedRules = new List<string>();
            string title = isWebsiteEntry ? "確認本地網站來源與入口候選白名單" : "確認自訂網頁來源與候選白名單";
            using (Form dlg = CreateBaseModal(title, 960, 680))
            {
                Panel pnlFoot = new Panel();
                pnlFoot.Dock = DockStyle.Bottom;
                pnlFoot.Height = 60;
                pnlFoot.BackColor = ColSubtleBg;
                pnlFoot.Padding = new Padding(22, 10, 22, 10);
                AddTopBorder(pnlFoot, ColBorder);

                Button bOk = MakePrimaryButton("確認暫選來源", 142, 40);
                bOk.DialogResult = DialogResult.OK;
                bOk.Dock = DockStyle.Right;
                Panel gap = new Panel { Dock = DockStyle.Right, Width = 12 };
                Button bCancel = MakeSecondaryButton("取消", 104, 40);
                bCancel.DialogResult = DialogResult.Cancel;
                bCancel.Dock = DockStyle.Right;
                pnlFoot.Controls.Add(bCancel);
                pnlFoot.Controls.Add(gap);
                pnlFoot.Controls.Add(bOk);

                Panel pnlBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 18, 22, 14) };

                TableLayoutPanel tlp = new TableLayoutPanel();
                tlp.Dock = DockStyle.Fill;
                tlp.ColumnCount = 1;
                tlp.RowCount = 4;
                tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tlp.RowStyles.Add(new RowStyle(SizeType.Percent, 60F));
                tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tlp.RowStyles.Add(new RowStyle(SizeType.Percent, 40F));

                Label lblIntro = new Label();
                lblIntro.Dock = DockStyle.Fill;
                lblIntro.AutoSize = true;
                lblIntro.MaximumSize = new Size(Math.Max(360, dlg.ClientSize.Width - 68), 0);
                lblIntro.Padding = new Padding(0, 0, 0, 10);
                lblIntro.Text = isWebsiteEntry
                    ? string.Format(
                        "分析入口：{0}\r\n" +
                        "本步驟僅分析入口 index.html 之靜態外部 HTTP/HTTPS 連結（不掃描其他子頁、不執行 JS），且尚未寫入正式檔案或系統白名單。\r\n" +
                        "website 內本地子頁／PDF／MP4 會由目錄規則自動放行；其他子頁、動態連結、轉址或外部資源請於「白名單管理」手動補充或匯入 TXT。\r\n" +
                        "請勾選要加入候選白名單的規則（可全部取消勾選）：",
                        analysis.SourcePath)
                    : string.Format(
                        "檔案：{0}\r\n" +
                        "確認後僅暫存來源與候選規則，尚未寫入正式首頁、設定檔或系統白名單；需按「更新首頁」或「套用設定」才會正式部署。\r\n" +
                        "請勾選要加入候選白名單的網站規則（可全部取消勾選）：",
                        Path.GetFileName(analysis.SourcePath));

                CheckedListBox clb = new CheckedListBox();
                clb.Dock = DockStyle.Fill;
                clb.IntegralHeight = false;
                clb.CheckOnClick = true;
                clb.Font = new Font("Consolas", 10.5F);
                for (int i = 0; i < analysis.DerivedAllowRules.Count; i++)
                {
                    clb.Items.Add(analysis.DerivedAllowRules[i], true);
                }

                Label lblWarn = new Label();
                lblWarn.Dock = DockStyle.Fill;
                lblWarn.AutoSize = true;
                lblWarn.Padding = new Padding(0, 12, 0, 6);
                lblWarn.Text = "簡易資源引用提示（僅供提醒，不會自動放行外部資源網域）：";

                TextBox tWarn = CreateReadOnlyMonoBox(analysis.ResourceWarnings.Count > 0
                    ? string.Join(Environment.NewLine, analysis.ResourceWarnings.ToArray())
                    : "未偵測到外部或相對資源引用。", true);

                tlp.Controls.Add(lblIntro, 0, 0);
                tlp.Controls.Add(clb, 0, 1);
                tlp.Controls.Add(lblWarn, 0, 2);
                tlp.Controls.Add(tWarn, 0, 3);

                pnlBody.Controls.Add(tlp);

                dlg.Controls.Add(pnlBody);
                dlg.Controls.Add(pnlFoot);
                dlg.AcceptButton = bOk;
                dlg.CancelButton = bCancel;

                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                for (int i = 0; i < clb.CheckedItems.Count; i++)
                {
                    confirmedRules.Add(clb.CheckedItems[i].ToString());
                }
                return true;
            }
        }

        private static TextBox CreateReadOnlyMonoBox(string text, bool wordWrap)
        {
            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.WordWrap = wordWrap;
            tb.ScrollBars = wordWrap ? ScrollBars.Vertical : ScrollBars.Both;
            tb.Dock = DockStyle.Fill;
            tb.BackColor = ColSubtleBg;
            tb.ForeColor = ColText;
            tb.Font = new Font("Consolas", 10.5F);
            tb.Text = text ?? string.Empty;
            return tb;
        }

        // =====================================================================
        // Folder Open, Admin Relaunch & Logs
        // =====================================================================
        private void OpenKioskDirectory()
        {
            if (_isBusy) return;
            try
            {
                if (!Directory.Exists(_kioskDirectory))
                {
                    MessageBox.Show(this, "首頁資料夾尚未建立：\n" + _kioskDirectory + "\n\n請先點選「更新首頁」、「套用設定」或匯入自訂網頁。",
                        "開啟首頁資料夾", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Process.Start("explorer.exe", _kioskDirectory);
            }
            catch (Exception ex)
            {
                AppendLog("開啟首頁資料夾失敗：" + ex.Message);
            }
        }

        private void PromptNeedAdmin()
        {
            DialogResult dr = MessageBox.Show(
                this,
                "此操作需要系統管理員權限。是否立即以系統管理員身分重新啟動 KioskSetup？",
                "需要管理員權限",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);
            if (dr == DialogResult.Yes)
            {
                RestartAsAdministrator();
            }
        }

        private void RestartAsAdministrator()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
                Application.Exit();
            }
            catch (Exception ex)
            {
                AppendLog("無法以系統管理員身分重啟：" + ex.Message);
            }
        }

        internal void AppendLog(string message)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message);
            _operationLogs.Add(line);
            if (_operationLogs.Count > 500)
            {
                _operationLogs.RemoveAt(0);
            }
            btnOpenLogs.Text = string.Format("操作紀錄 ({0})", _operationLogs.Count);
            if (_isBusy)
            {
                UpdateLatestStatus(message, ColPrimary);
            }
        }

        internal void UpdateLatestStatus(string text, Color dotColor)
        {
            string clean = string.IsNullOrWhiteSpace(text) ? "就緒" : text.Trim();
            lblLatestStatusDot.ForeColor = dotColor;
            lblLatestStatus.Text = clean;
            toolTip.SetToolTip(lblLatestStatus, clean);
            toolTip.SetToolTip(pnlLatestStatus, clean);

            if (dotColor == ColPrimary)
            {
                pnlLatestStatus.BackColor = ColPrimarySoft;
                SetBoxBorderColor(pnlLatestStatus, Color.FromArgb(176, 208, 240));
            }
            else if (dotColor == ColDanger)
            {
                pnlLatestStatus.BackColor = ColDangerBg;
                SetBoxBorderColor(pnlLatestStatus, ColDangerBorder);
            }
            else if (dotColor == ColWarn)
            {
                pnlLatestStatus.BackColor = ColWarnBg;
                SetBoxBorderColor(pnlLatestStatus, ColWarnBorder);
            }
            else
            {
                pnlLatestStatus.BackColor = Color.FromArgb(236, 247, 239);
                SetBoxBorderColor(pnlLatestStatus, ColSuccessBorder);
            }
        }

        private void SafeUiInvoke(Action action)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            if (this.InvokeRequired) this.BeginInvoke(action);
            else action();
        }
    }
}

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

        private readonly string _kioskDirectory;
        private readonly string _settingsPath;
        private readonly bool _isAdmin;
        private readonly WindowsVersionInfo _winInfo;
        private readonly List<string> _operationLogs = new List<string>();

        private KioskSettings _settings;
        private KioskAccessResult _lastAccessQuery;
        private EdgePolicySnapshot _lastGpoSnapshot;
        private string _lastGpoError;
        private MachineUrlBlocklistCheckResult _lastPreflightCheck;

        private bool _isBusy;
        private bool _isApplyingSettings;
        private bool _envExpanded;
        private bool _derivedWhitelistExpanded;
        private bool _resizingEntriesColumns;
        private int _activePageIndex;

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
            bool settingsLoadFailed = LoadSettingsFromDisk();
            SwitchPage(0);
            RefreshLiveStatusAsync(settingsLoadFailed);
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
                if (_isApplyingSettings) return;
                if (rdoModeTemplate.Checked)
                {
                    if (rdoModeCustomHtml.Checked) rdoModeCustomHtml.Checked = false;
                    UpdateHomepageModeUi();
                }
            };
            rdoModeCustomHtml.CheckedChanged += delegate
            {
                if (_isApplyingSettings) return;
                if (rdoModeCustomHtml.Checked)
                {
                    if (rdoModeTemplate.Checked) rdoModeTemplate.Checked = false;
                    UpdateHomepageModeUi();
                }
            };
            WireClickableSubtree(pnlModeTemplateCard, delegate { if (!_isBusy) rdoModeTemplate.Checked = true; });
            WireClickableSubtree(pnlModeCustomCard, delegate { if (!_isBusy) rdoModeCustomHtml.Checked = true; });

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
            btnRemoveCustomRule.Click += delegate { RemoveSelectedCustomRule(); };
            btnCopyAiPrompt.Click += delegate { CopyAiPromptToClipboard(); };
            btnExportAiPrompt.Click += delegate { ExportAiPromptToFile(); };
            btnViewAiPrompt.Click += delegate { ShowAiPromptDialog(); };

            // Whitelist page
            btnWhitelistHelp.Click += delegate { ShowWhitelistHelpDialog(); };
            txtManualRules.TextChanged += delegate
            {
                if (_isApplyingSettings) return;
                RefreshWhitelistPreviewFromUi();
                UpdateOverviewQuickSummaries();
            };

            // Settings page
            txtDisplayName.TextChanged += delegate { if (_isApplyingSettings) return; UpdateOverviewQuickSummaries(); };
            numIdleMinutes.ValueChanged += delegate { if (_isApplyingSettings) return; UpdateOverviewQuickSummaries(); };
            cboEdgeScale.SelectedIndexChanged += delegate { if (_isApplyingSettings) return; UpdateOverviewQuickSummaries(); };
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
            try
            {
                _settings = KioskSettings.Load(_settingsPath);
                ApplySettingsToControls();
                if (File.Exists(_settingsPath))
                {
                    AppendLog("已載入上次儲存的設定檔：" + _settingsPath);
                }
                else
                {
                    AppendLog("尚未找到 settings.json，已載入預設設定。");
                }
                return false;
            }
            catch (Exception ex)
            {
                _settings = KioskSettings.CreateDefault();
                ApplySettingsToControls();
                AppendLog("讀取 settings.json 失敗，已改用預設設定：" + ex.Message);
                UpdateLatestStatus("讀取設定檔失敗，已改用預設設定", ColWarn);
                return true;
            }
        }

        private void ApplySettingsToControls()
        {
            _isApplyingSettings = true;
            try
            {
                bool isCustomMode = string.Equals(_settings.HomepageMode, KioskSettings.ModeCustomHtml, StringComparison.OrdinalIgnoreCase);

                txtDisplayName.Text = _settings.DisplayName;
                int idle = _settings.IdleTimeoutMinutes;
                if (idle < (int)numIdleMinutes.Minimum) idle = (int)numIdleMinutes.Minimum;
                if (idle > (int)numIdleMinutes.Maximum) idle = (int)numIdleMinutes.Maximum;
                numIdleMinutes.Value = idle;
                cboEdgeScale.SelectedIndex = ScalePercentToIndex(_settings.EdgeScalePercent);
                chkDesktopShortcut.Checked = _settings.CreateDesktopShortcut;

                rdoModeCustomHtml.Checked = isCustomMode;
                rdoModeTemplate.Checked = !isCustomMode;

                txtManualRules.Text = string.Join(Environment.NewLine, _settings.ManualAllowlist.ToArray());

                txtHpTitle.Text = _settings.Title;
                txtHpSubtitle.Text = _settings.Subtitle;
                txtHpFooter.Text = _settings.FooterText;
                UpdateImageLabels();
                RefreshEntriesListView();
                RefreshCustomConfirmedRulesList();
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
                if (trimmed.Length > 0) manual.Add(trimmed);
            }
            _settings.ManualAllowlist = manual;

            _settings.HomepageMode = rdoModeCustomHtml.Checked ? KioskSettings.ModeCustomHtml : KioskSettings.ModeTemplate;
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
                lblFooterHint.Text = "「僅儲存設定」只會保存設定檔；點選「套用設定」才會寫入這台電腦。";
            }

            UpdateLatestStatus(statusText, statusColor);

            btnRefreshStatus.Enabled = !busy;
            btnSaveOnly.Enabled = !busy;
            btnApplyUnified.Enabled = !busy;
            btnUpdateHomepage.Enabled = !busy;
            btnRestartAdmin.Enabled = !busy;
            btnOverviewRestartAdmin.Enabled = !busy;
            btnOpenDiagnostics.Enabled = !busy;
            lnkEnvDiagnostics.Enabled = !busy;
            lnkSettingsDiagnostics.Enabled = !busy;

            // Disable editing controls and homepage mutation actions while background work runs (BCD-03)
            pnlModeTemplateCard.Enabled = !busy;
            pnlModeCustomCard.Enabled = !busy;
            txtHpTitle.Enabled = !busy;
            txtHpSubtitle.Enabled = !busy;
            txtHpFooter.Enabled = !busy;
            btnChooseBg.Enabled = !busy;
            btnChooseLogo.Enabled = !busy;
            if (busy)
            {
                btnClearBg.Enabled = false;
                btnClearLogo.Enabled = false;
            }
            else if (_settings != null)
            {
                UpdateImageLabels();
            }
            btnEntryAdd.Enabled = !busy;
            btnEntryEdit.Enabled = !busy;
            btnEntryDelete.Enabled = !busy;
            btnEntryUp.Enabled = !busy;
            btnEntryDown.Enabled = !busy;
            lvEntries.Enabled = !busy;
            btnImportCustomHtml.Enabled = !busy;
            btnRemoveCustomRule.Enabled = !busy;
            lstCustomConfirmedRules.Enabled = !busy;

            txtManualRules.Enabled = !busy;

            txtDisplayName.Enabled = !busy;
            numIdleMinutes.Enabled = !busy;
            cboEdgeScale.Enabled = !busy;
            chkDesktopShortcut.Enabled = !busy;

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
            if (_settings == null) return;
            bool isCustom = rdoModeCustomHtml.Checked;
            lblQuickHomepageSummary.Text = isCustom
                ? string.Format("自訂網頁・{0} 條已確認規則", _settings.CustomHtmlConfirmedRules.Count)
                : string.Format("內建範本・{0} 個網站按鈕", _settings.Entries.Count);

            WhitelistSummary wl = WhitelistManager.BuildSummary(_kioskDirectory, _settings);
            lblQuickWhitelistSummary.Text = string.Format("自動 {0} 筆 ＋ 手動 {1} 筆",
                wl.DerivedRules.Count,
                wl.ManualRules.Count);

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
                                else if (string.Equals(baseText, "讀取設定檔失敗，已改用預設設定", StringComparison.Ordinal))
                                {
                                    combined = "讀取設定檔失敗，已用預設；狀態檢查失敗。";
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
                        bool needsAttention = !aa.CleanupSucceeded || aa.State == AssignedAccessState.ExternalKiosk;
                        if (aa.State == AssignedAccessState.ManagedByKioskSetup)
                        {
                            if (string.IsNullOrWhiteSpace(aa.KioskSid) ||
                                !string.IsNullOrEmpty(gpoError) ||
                                gpo == null ||
                                GetMissingRequiredPolicies(gpo, KioskAccess.GetHomepageFileUri(_kioskDirectory)).Count > 0)
                            {
                                needsAttention = true;
                            }
                        }
                        SetBusy(
                            false,
                            needsAttention ? "電腦狀態檢查完成（需檢核）。" : "電腦狀態檢查完成。",
                            needsAttention ? ColWarn : ColSuccess);
                    }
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

            bool hasHomepageAllow = false;
            if (gpo.UrlAllowlist != null && !string.IsNullOrEmpty(requiredHomepageUri))
            {
                for (int i = 0; i < gpo.UrlAllowlist.Count; i++)
                {
                    if (string.Equals((gpo.UrlAllowlist[i].Value ?? string.Empty).Trim(), requiredHomepageUri, StringComparison.Ordinal))
                    {
                        hasHomepageAllow = true;
                        break;
                    }
                }
            }
            if (!hasHomepageAllow)
            {
                missing.Add("必要首頁白名單 (" + requiredHomepageUri + ")");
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
                UpdateRemoveButtonState();
                return;
            }

            if (!aa.CleanupSucceeded)
            {
                AppendLog("警告：查詢暫存排程清除失敗：" + (aa.CleanupError ?? "未知錯誤"));
            }

            if (aa.State == AssignedAccessState.None)
            {
                SetStatusVisual("i", ColWarn, ColWarnBg, ColWarnBorder,
                    "尚未啟用圖書館專用模式",
                    "一般模式",
                    "這台電腦目前為一般登入模式。調整好首頁、白名單與畫面設定後，按右下角「套用設定」即可啟用。");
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
                int? idle = KioskAccess.ExtractIdleTimeoutFromArguments(edgeArgs);
                int scale = KioskAccess.ExtractEdgeScalePercentFromArguments(edgeArgs);

                string requiredUri = KioskAccess.GetHomepageFileUri(_kioskDirectory);
                List<string> missingPolicies = (string.IsNullOrEmpty(gpoError) && gpo != null)
                    ? GetMissingRequiredPolicies(gpo, requiredUri)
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
                        ? (gpo.UrlAllowlist.Count + " 筆（政策不完整）")
                        : (gpo.UrlAllowlist.Count + " 筆");
                }
                else
                {
                    lblMetricWhitelist.Text = "未確認";
                }

                if (string.IsNullOrWhiteSpace(aa.KioskSid))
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
                else if (missingPolicies != null && missingPolicies.Count > 0)
                {
                    string missingText = string.Join("、", missingPolicies.ToArray());
                    SetStatusVisual("!", ColWarn, ColWarnBg, ColWarnBorder,
                        "已設定專用模式，瀏覽器政策需檢查",
                        "需檢核",
                        "已偵測到專用模式設定，但目標帳號的瀏覽器政策缺少必要項目：" + missingText + "。請重新套用設定或查看左下「系統診斷」。");
                    AppendLog(string.Format("查詢結果：已設定專用模式（帳號={0}，SID={1}），但瀏覽器政策不完整，缺少：{2}。",
                        aa.KioskAccount ?? "?", aa.KioskSid, missingText));
                }
                else
                {
                    SetStatusVisual("✓", ColSuccess, ColSuccessBg, ColSuccessBorder,
                        "已完成圖書館專用模式設定",
                        "已設定",
                        "已寫入圖書館專用模式與必要瀏覽器政策；實際登入與網站限制請於重新開機後確認。");
                    AppendLog(string.Format("查詢結果：已完成圖書館專用模式設定（ManagedByKioskSetup），帳號={0}，SID={1}。",
                        aa.KioskAccount ?? "?", aa.KioskSid));
                }
            }

            UpdateRemoveButtonState();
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
        // Unified Bottom Actions: Save Settings Only & Apply Settings
        // =====================================================================
        private void SaveSettingsOnlyWithFeedback()
        {
            if (_isBusy) return;
            if (!_isAdmin && !Directory.Exists(_kioskDirectory))
            {
                AppendLog("首次建立 Kiosk 目錄並設定權限需要系統管理員權限。");
                UpdateLatestStatus("首次建立目錄需要管理員權限", ColWarn);
                PromptNeedAdmin();
                return;
            }
            try
            {
                ReadControlsIntoSettings();
                KioskWorkflow.SaveSettingsOnly(_kioskDirectory, _settings, _isAdmin);
                AppendLog("已儲存設定檔 (settings.json)，尚未套用至 Windows 系統。");
                UpdateLatestStatus("已儲存設定檔（尚未套用）", ColPrimary);
                UpdateOverviewQuickSummaries();
                LoadEnvironmentInfo();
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

            ReadControlsIntoSettings();
            WhitelistSummary wlSummary = WhitelistManager.BuildSummary(_kioskDirectory, _settings);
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

            bool isAlreadyEnabled =
                _lastAccessQuery != null &&
                _lastAccessQuery.Ok &&
                _lastAccessQuery.State == AssignedAccessState.ManagedByKioskSetup;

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

            ApplyScopeChoice choice;
            if (!ShowApplyConfirmDialog(isAlreadyEnabled, wlSummary, out choice))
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
                ExecuteHomepageOnlyUpdate();
            }
            else if (choice == ApplyScopeChoice.WhitelistOnly)
            {
                ExecuteWhitelistOnlyUpdate(wlSummary);
            }
            else if (choice == ApplyScopeChoice.HomepageAndWhitelist)
            {
                ExecuteHomepageThenWhitelistUpdate(wlSummary);
            }
            else
            {
                ExecuteFullApply(wlSummary);
            }
        }

        private void UpdateHomepageFromDesignPage()
        {
            if (_isBusy) return;
            ReadControlsIntoSettings();
            ExecuteHomepageOnlyUpdate();
        }

        private void ExecuteHomepageOnlyUpdate()
        {
            if (!_isAdmin && !Directory.Exists(_kioskDirectory))
            {
                AppendLog("首次建立 Kiosk 目錄並設定權限需要系統管理員權限。");
                UpdateLatestStatus("首次建立目錄需要管理員權限", ColWarn);
                PromptNeedAdmin();
                return;
            }
            SetBusy(true, "正在更新首頁畫面，請稍候……");
            AppendLog("=== 開始只更新首頁（不異動系統帳號與白名單）===");
            try
            {
                KioskWorkflow.SaveHomepageAndSettingsOnly(_kioskDirectory, _settings, true);
                string msg = _settings.HomepageMode == KioskSettings.ModeCustomHtml
                    ? "已儲存設定檔（自訂 HTML 維持原樣不改寫）。若有新增網站，請記得套用白名單。"
                    : "已更新首頁。若有新增網站，請記得套用白名單。";
                AppendLog(msg);
                SetBusy(false, "首頁畫面已更新。");
                UpdateOverviewQuickSummaries();
                LoadEnvironmentInfo();
                MessageBox.Show(this, msg, "首頁更新完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (UnauthorizedAccessException ex)
            {
                AppendLog("更新首頁失敗（權限不足）：" + ex.Message);
                SetBusy(false, "首頁更新失敗", ColDanger);
                if (!_isAdmin)
                {
                    PromptNeedAdmin();
                }
                else
                {
                    MessageBox.Show(this, "更新首頁失敗（目錄寫入權限不足）：\n" + ex.Message, "更新未完成",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                AppendLog("更新首頁失敗：" + ex.Message);
                SetBusy(false, "首頁更新失敗", ColDanger);
                MessageBox.Show(this, "更新首頁失敗：\n" + ex.Message, "更新未完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ExecuteWhitelistOnlyUpdate(WhitelistSummary summary)
        {
            SetBusy(true, "正在更新白名單政策，請稍候……");
            AppendLog("=== 開始只更新白名單 ===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                KioskUpdateWhitelistResult res;
                try
                {
                    res = KioskWorkflow.UpdateWhitelistOnly(
                        _kioskDirectory,
                        _settings,
                        delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); });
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
                    SetBusy(false, res.Ok ? "白名單已更新。" : "白名單更新失敗", res.Ok ? ColSuccess : ColDanger);
                    if (!res.Ok)
                    {
                        string detail = string.Format("失敗階段：{0}\n原因：{1}", res.FailedStage ?? "-", res.Error ?? "未知錯誤");
                        AppendLog("白名單更新失敗：" + detail.Replace("\n", " "));
                        MessageBox.Show(this, detail, "更新未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        DialogResult reboot = MessageBox.Show(
                            this,
                            string.Format(
                                "已更新允許網站白名單（共 {0} 筆），未解除專用模式亦未重建帳號。\n\n建議重新開機一次讓專用模式套用最新白名單。\n是否立即重新啟動？",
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

        private void ExecuteHomepageThenWhitelistUpdate(WhitelistSummary summary)
        {
            SetBusy(true, "正在循序更新首頁與白名單，請稍候……");
            AppendLog("=== 開始更新首頁與白名單（步驟 1：首頁，步驟 2：白名單）===");

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    KioskWorkflow.SaveHomepageAndSettingsOnly(_kioskDirectory, _settings, true);
                    SafeUiInvoke(delegate { AppendLog("  步驟 1 完成：已更新首頁與設定檔。"); });
                }
                catch (Exception ex)
                {
                    SafeUiInvoke(delegate
                    {
                        SetBusy(false, "首頁更新失敗", ColDanger);
                        AppendLog("步驟 1（更新首頁）失敗：" + ex.Message);
                        MessageBox.Show(
                            this,
                            "步驟 1（更新首頁）失敗，已停止更新白名單：\n" + ex.Message,
                            "更新未完成",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    });
                    return;
                }

                KioskUpdateWhitelistResult wlRes;
                try
                {
                    wlRes = KioskWorkflow.UpdateWhitelistOnly(
                        _kioskDirectory,
                        _settings,
                        delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); });
                }
                catch (Exception ex)
                {
                    wlRes = new KioskUpdateWhitelistResult();
                    wlRes.Ok = false;
                    wlRes.FailedStage = "更新白名單";
                    wlRes.Error = ex.Message;
                }

                SafeUiInvoke(delegate
                {
                    SetBusy(false, wlRes.Ok ? "首頁與白名單已更新。" : "首頁已更新，但白名單更新失敗", wlRes.Ok ? ColSuccess : ColDanger);
                    if (!wlRes.Ok)
                    {
                        string detail = string.Format(
                            "步驟 1（首頁與設定檔）已更新完成，但步驟 2（白名單）失敗（不自動回滾）：\n\n失敗階段：{0}\n原因：{1}",
                            wlRes.FailedStage ?? "-",
                            wlRes.Error ?? "未知錯誤");
                        AppendLog("步驟 2（更新白名單）失敗：" + (wlRes.Error ?? "未知錯誤"));
                        MessageBox.Show(this, detail, "部分更新失敗", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        DialogResult reboot = MessageBox.Show(
                            this,
                            string.Format(
                                "已循序更新首頁與允許網站白名單（共 {0} 筆），未解除專用模式亦未重建帳號。\n\n建議重新開機一次確認最新設定生效。\n是否立即重新啟動？",
                                wlRes.PolicySnapshot == null ? summary.Count : wlRes.PolicySnapshot.UrlAllowlist.Count),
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

        private void ExecuteFullApply(WhitelistSummary wlSummary)
        {
            KioskApplyOptions options = new KioskApplyOptions();
            options.KioskDirectory = _kioskDirectory;
            options.Settings = _settings;
            options.FinalAllowlist = wlSummary.FinalMergedRules;
            options.OverwriteHomepage = string.Equals(_settings.HomepageMode, KioskSettings.ModeTemplate, StringComparison.OrdinalIgnoreCase);
            options.UrlBlocklistPrompt = PromptMachineUrlBlocklist;
            options.Log = delegate(string msg) { SafeUiInvoke(delegate { AppendLog(msg); }); };

            SetBusy(true, "正在套用設定，請稍候……");
            AppendLog("=== 開始完整套用所有設定 ===");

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
                    Color doneColor = res.Ok ? ColSuccess : (res.Cancelled ? ColWarn : ColDanger);
                    string doneText = res.Ok
                        ? "設定套用完成。"
                        : (res.Cancelled ? "已取消本次套用" : ("套用失敗：" + (res.FailedStage ?? "錯誤")));
                    SetBusy(false, doneText, doneColor);
                    if (res.Cancelled)
                    {
                        MessageBox.Show(this, "已取消本次套用，未修改系統設定。", "已取消",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else if (!res.Ok)
                    {
                        string detail = string.Format("失敗階段：{0}\n原因：{1}", res.FailedStage ?? "-", res.Error ?? "未知錯誤");
                        AppendLog("套用失敗：" + detail.Replace("\n", " "));
                        MessageBox.Show(this, detail, "套用未完成",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        string extra = string.Empty;
                        if (res.DeletedEmptyMachineUrlBlocklist)
                        {
                            extra += "\n• 已依確認移除整機空白 URLBlocklist 機碼。";
                        }
                        if (res.ShortcutCreated)
                        {
                            extra += "\n• 已建立管理員桌面捷徑：" + res.ShortcutPath;
                        }
                        else if (!string.IsNullOrEmpty(res.ShortcutError))
                        {
                            extra += "\n• 注意：桌面捷徑建立失敗：" + res.ShortcutError;
                        }

                        DialogResult reboot = MessageBox.Show(
                            this,
                            string.Format(
                                "圖書館專用模式設定已寫入完成！\n\n目標帳號：{0}{1}\n\n" +
                                "需要重新啟動電腦一次，讓自動登入與網站限制生效。\n是否立即重新啟動？",
                                res.KioskAccount ?? "-",
                                extra),
                            "套用完成",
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
                    if (res.NativeRemoveSucceeded && res.DataCleanupFailed)
                    {
                        SetBusy(false, "專用模式已解除，資料清除未完成", ColDanger);
                        AppendLog(res.Error ?? ("專用模式已解除，資料清除未完成：" + res.DataCleanupError));
                        string partialSummary =
                            "專用模式已解除，資料清除未完成。\n\n" +
                            "原因：" + (res.DataCleanupError ?? "未知錯誤") + "\n\n" +
                            string.Format("• 已刪除檔案：{0} 個；刪除空資料夾：{1}；刪除桌面捷徑：{2}\n\n",
                                res.DeletedFiles.Count,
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
                        SetBusy(false, res.Ok ? "解除完成。" : ("解除失敗：" + (res.FailedStage ?? "錯誤")), res.Ok ? ColSuccess : ColDanger);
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
                                summary += "• 已保留首頁檔案、設定檔與管理員桌面捷徑。\n";
                            }
                            else
                            {
                                summary += string.Format("• 已刪除檔案：{0} 個；刪除空資料夾：{1}；刪除桌面捷徑：{2}\n",
                                    res.DeletedFiles.Count,
                                    res.DeletedEmptyDirectory ? "是" : "否",
                                    res.DeletedShortcut ? "是" : "否");
                            }
                            summary += "\n建議重新啟動電腦一次，確認恢復正常 Windows 登入。\n是否立即重新啟動？";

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

                    RefreshLiveStatusAsync(!res.Ok);
                });
            });
        }

        // =====================================================================
        // Homepage Management (Template, Images, Entries, Custom HTML, AI Prompt)
        // =====================================================================
        private void UpdateHomepageModeUi()
        {
            bool isCustom = rdoModeCustomHtml.Checked;
            pnlTemplateSection.Visible = !isCustom;
            pnlCustomSection.Visible = isCustom;

            pnlModeTemplateCard.BackColor = !isCustom ? ColPrimarySoft : ColSurface;
            SetBoxBorderColor(pnlModeTemplateCard, !isCustom ? ColPrimary : ColBorder);

            pnlModeCustomCard.BackColor = isCustom ? ColPrimarySoft : ColSurface;
            SetBoxBorderColor(pnlModeCustomCard, isCustom ? ColPrimary : ColBorder);

            if (_settings != null)
            {
                _settings.HomepageMode = isCustom ? KioskSettings.ModeCustomHtml : KioskSettings.ModeTemplate;
            }
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void UpdateImageLabels()
        {
            bool hasBg = !string.IsNullOrWhiteSpace(_settings.BackgroundImageDataUri);
            bool hasLogo = !string.IsNullOrWhiteSpace(_settings.LogoImageDataUri);
            lblBgInfo.Text = DescribeDataUri(_settings.BackgroundImageDataUri, "預設柔和藍底");
            lblLogoInfo.Text = DescribeDataUri(_settings.LogoImageDataUri, "未設定");
            btnClearBg.Enabled = hasBg;
            btnClearLogo.Enabled = hasLogo;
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

        private void RefreshCustomConfirmedRulesList()
        {
            lstCustomConfirmedRules.Items.Clear();
            for (int i = 0; i < _settings.CustomHtmlConfirmedRules.Count; i++)
            {
                lstCustomConfirmedRules.Items.Add(_settings.CustomHtmlConfirmedRules[i]);
            }
            if (File.Exists(Path.Combine(_kioskDirectory, "index.html")) &&
                string.Equals(_settings.HomepageMode, KioskSettings.ModeCustomHtml, StringComparison.OrdinalIgnoreCase))
            {
                lblCustomHtmlStatus.Text = string.Format("已就緒：index.html（共 {0} 條已確認的白名單規則）",
                    _settings.CustomHtmlConfirmedRules.Count);
            }
            else if (!File.Exists(Path.Combine(_kioskDirectory, "index.html")))
            {
                lblCustomHtmlStatus.Text = "尚未匯入自訂網頁檔。請選擇單一 .html 檔案（原樣複製為 index.html）。";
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
            if (!_isAdmin && !Directory.Exists(_kioskDirectory))
            {
                AppendLog("首次建立 Kiosk 目錄並匯入自訂 HTML 需要系統管理員權限。");
                UpdateLatestStatus("首次建立目錄需要管理員權限", ColWarn);
                PromptNeedAdmin();
                return;
            }
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "選擇自包含的單一 HTML 檔案";
                ofd.Filter = "HTML 檔案 (*.html;*.htm)|*.html;*.htm|所有檔案 (*.*)|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    HtmlImportAnalysis analysis = LauncherManager.AnalyzeCustomHtmlFile(ofd.FileName);
                    List<string> confirmedRules;
                    if (!ShowCustomHtmlImportConfirmDialog(analysis, out confirmedRules))
                    {
                        AppendLog("已取消匯入自訂 HTML。");
                        return;
                    }

                    KioskWorkflow.ImportCustomHtmlAndSaveSettings(
                        ofd.FileName,
                        _kioskDirectory,
                        _settings,
                        confirmedRules,
                        _isAdmin);

                    lblCustomHtmlStatus.Text = string.Format("已原樣匯入：{0}（擷取 {1} 筆連結，確認 {2} 條規則）",
                        Path.GetFileName(ofd.FileName),
                        analysis.DiscoveredUrls.Count,
                        confirmedRules.Count);
                    txtCustomWarnings.Text = analysis.ResourceWarnings.Count > 0
                        ? string.Join(Environment.NewLine, analysis.ResourceWarnings.ToArray())
                        : "未偵測到外部 script/link/img/iframe 或相對資源引用。（仍建議於專用模式實機測試。）";
                    RefreshCustomConfirmedRulesList();
                    RefreshWhitelistPreviewFromUi();
                    UpdateOverviewQuickSummaries();
                    LoadEnvironmentInfo();
                    AppendLog("已原樣複製自訂 HTML 至 " + Path.Combine(_kioskDirectory, "index.html"));
                    UpdateLatestStatus("已匯入自訂首頁（尚未套用至系統）", ColPrimary);
                }
                catch (UnauthorizedAccessException ex)
                {
                    AppendLog("匯入自訂 HTML 失敗（權限不足）：" + ex.Message);
                    UpdateLatestStatus("匯入自訂 HTML 失敗（權限不足）", ColDanger);
                    if (!_isAdmin)
                    {
                        PromptNeedAdmin();
                    }
                    else
                    {
                        MessageBox.Show(this, "匯入 HTML 失敗（目錄權限不足）：\n" + ex.Message, "匯入錯誤",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                catch (Exception ex)
                {
                    AppendLog("匯入自訂 HTML 失敗：" + ex.Message);
                    UpdateLatestStatus("匯入自訂 HTML 失敗", ColDanger);
                    MessageBox.Show(this, "匯入 HTML 失敗：\n" + ex.Message, "匯入錯誤",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void RemoveSelectedCustomRule()
        {
            if (_isBusy) return;
            int idx = lstCustomConfirmedRules.SelectedIndex;
            if (idx < 0 || idx >= _settings.CustomHtmlConfirmedRules.Count) return;
            _settings.CustomHtmlConfirmedRules.RemoveAt(idx);
            RefreshCustomConfirmedRulesList();
            RefreshWhitelistPreviewFromUi();
            UpdateOverviewQuickSummaries();
        }

        private void CopyAiPromptToClipboard()
        {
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

        // =====================================================================
        // Whitelist Live Merge Preview
        // =====================================================================
        private void RefreshWhitelistPreviewFromUi()
        {
            if (_settings == null) return;

            List<string> manual = new List<string>();
            string[] lines = (txtManualRules.Text ?? string.Empty).Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length > 0) manual.Add(trimmed);
            }
            _settings.ManualAllowlist = manual;
            _settings.HomepageMode = rdoModeCustomHtml.Checked ? KioskSettings.ModeCustomHtml : KioskSettings.ModeTemplate;

            WhitelistSummary summary = WhitelistManager.BuildSummary(_kioskDirectory, _settings);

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
                lstFinalRules.Items.Add(string.Format("{0}.  {1}", i + 1, summary.FinalMergedRules[i]));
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
            bool isAlreadyEnabled,
            WhitelistSummary wlSummary,
            out Func<ApplyScopeChoice> getChoice)
        {
            int dlgWidth = isAlreadyEnabled ? 930 : 860;
            int dlgHeight = isAlreadyEnabled ? 680 : 460;
            Form dlg = CreateBaseModal(
                isAlreadyEnabled ? "更新圖書館專用模式設定" : "確認啟用圖書館專用模式",
                dlgWidth,
                dlgHeight);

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
            pnlBody.Padding = new Padding(24, 20, 24, 16);

            int maxTextW = Math.Max(360, dlg.ClientSize.Width - 68);

            Label lblIntro = new Label();
            lblIntro.Dock = DockStyle.Top;
            lblIntro.AutoSize = true;
            lblIntro.MaximumSize = new Size(maxTextW, 0);
            lblIntro.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblIntro.Text = isAlreadyEnabled
                ? "這台電腦已完成圖書館專用模式設定，請選擇本次要執行的更新方式："
                : "即將在這台電腦啟用圖書館專用模式，以下為目前設定摘要：";

            Panel sp1 = new Panel();
            sp1.Dock = DockStyle.Top;
            sp1.Height = 14;

            Panel pnlSummary = new Panel();
            pnlSummary.Dock = DockStyle.Top;
            pnlSummary.AutoSize = true;
            pnlSummary.BackColor = ColSubtleBg;
            pnlSummary.Padding = new Padding(18, 14, 18, 14);
            AddBoxBorder(pnlSummary, ColBorder);

            string modeText = _settings.HomepageMode == KioskSettings.ModeCustomHtml
                ? "自訂網頁 (HTML，原樣保留)"
                : string.Format("內建範本（{0} 個網站按鈕）", _settings.Entries.Count);
            Label lblSum = new Label();
            lblSum.Dock = DockStyle.Top;
            lblSum.AutoSize = true;
            lblSum.MaximumSize = new Size(maxTextW - 36, 0);
            lblSum.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblSum.Text = string.Format(
                "• 首頁設定：{0}\r\n" +
                "• 白名單規則：共 {1} 筆（含必要本機首頁）\r\n" +
                "• 開機登入名稱：{2}　｜　閒置自動重設：{3}\r\n" +
                "• 瀏覽器顯示比例：{4}　｜　管理員桌面捷徑：{5}",
                modeText,
                wlSummary.Count,
                _settings.DisplayName,
                _settings.IdleTimeoutMinutes > 0 ? (_settings.IdleTimeoutMinutes + " 分鐘") : "關閉",
                FormatScaleDisplay(_settings.EdgeScalePercent),
                _settings.CreateDesktopShortcut ? "建立" : "不建立");
            pnlSummary.Controls.Add(lblSum);

            RadioButton rbHomepage = null;
            RadioButton rbWhitelist = null;
            RadioButton rbBoth = null;
            RadioButton rbFull = null;

            Panel pnlChoices = new Panel();
            pnlChoices.Dock = DockStyle.Top;
            pnlChoices.AutoSize = true;
            pnlChoices.Padding = new Padding(0, 18, 0, 0);

            if (isAlreadyEnabled)
            {
                Label lblScopeTitle = new Label();
                lblScopeTitle.Text = "更新方式（均不解除專用模式、不重建帳號）：";
                lblScopeTitle.Dock = DockStyle.Top;
                lblScopeTitle.Height = 32;
                lblScopeTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

                TableLayoutPanel tlpRadios = new TableLayoutPanel();
                tlpRadios.Dock = DockStyle.Top;
                tlpRadios.ColumnCount = 2;
                tlpRadios.RowCount = 2;
                tlpRadios.Height = 96;
                tlpRadios.Padding = new Padding(4, 4, 4, 4);
                tlpRadios.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
                tlpRadios.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
                tlpRadios.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
                tlpRadios.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

                rbHomepage = new RadioButton { Text = "只更新首頁", Dock = DockStyle.Fill, Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136) };
                rbWhitelist = new RadioButton { Text = "只更新白名單", Dock = DockStyle.Fill, Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136) };
                rbBoth = new RadioButton { Text = "更新首頁與白名單", Dock = DockStyle.Fill, Checked = true, Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136) };
                rbFull = new RadioButton { Text = "完整套用所有設定", Dock = DockStyle.Fill, Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136) };

                tlpRadios.Controls.Add(rbHomepage, 0, 0);
                tlpRadios.Controls.Add(rbWhitelist, 1, 0);
                tlpRadios.Controls.Add(rbBoth, 0, 1);
                tlpRadios.Controls.Add(rbFull, 1, 1);

                // Shared explanation area dynamically updated by selected radio
                Panel pnlExplain = new Panel();
                pnlExplain.Dock = DockStyle.Top;
                pnlExplain.AutoSize = true;
                pnlExplain.MinimumSize = new Size(0, 96);
                pnlExplain.BackColor = ColPrimarySoft;
                pnlExplain.Padding = new Padding(18, 14, 18, 14);
                AddBoxBorder(pnlExplain, ColPrimary);

                Label lblExplain = new Label();
                lblExplain.Dock = DockStyle.Top;
                lblExplain.AutoSize = true;
                lblExplain.MaximumSize = new Size(maxTextW - 36, 0);
                lblExplain.ForeColor = ColText;
                lblExplain.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
                pnlExplain.Controls.Add(lblExplain);

                Action updateExplain = delegate
                {
                    if (rbHomepage.Checked)
                    {
                        lblExplain.Text = "操作說明：\r\n僅重新產生首頁 index.html（自訂 HTML 維持原樣不改寫）並儲存設定檔，適合單純修改標題、背景、Logo 或按鈕外觀；不會異動 Windows 帳號、Assigned Access 或白名單政策。";
                    }
                    else if (rbWhitelist.Checked)
                    {
                        lblExplain.Text = "操作說明：\r\n重新確認目前專用模式帳號後，完整更新該帳號的瀏覽器白名單政策並執行原則更新；不會改動首頁檔案，也不會解除或重建專用模式帳號。";
                    }
                    else if (rbBoth.Checked)
                    {
                        lblExplain.Text = "操作說明：\r\n依序更新首頁檔案與目標帳號的瀏覽器白名單政策，適合修改網站按鈕、調整首頁內容或新增允許網址；不重新套用登入名稱、閒置時間與顯示比例。";
                    }
                    else
                    {
                        lblExplain.Text = "操作說明：\r\n完整套用首頁、白名單、開機登入名稱、閒置自動重設、Edge 顯示比例與管理員桌面捷徑（就地更新既有設定，不先解除也不重建帳號）。";
                    }
                };
                rbHomepage.CheckedChanged += delegate { if (rbHomepage.Checked) updateExplain(); };
                rbWhitelist.CheckedChanged += delegate { if (rbWhitelist.Checked) updateExplain(); };
                rbBoth.CheckedChanged += delegate { if (rbBoth.Checked) updateExplain(); };
                rbFull.CheckedChanged += delegate { if (rbFull.Checked) updateExplain(); };
                updateExplain();

                Panel spEx = new Panel { Dock = DockStyle.Top, Height = 12 };
                pnlChoices.Controls.Add(pnlExplain);
                pnlChoices.Controls.Add(spEx);
                pnlChoices.Controls.Add(tlpRadios);
                pnlChoices.Controls.Add(lblScopeTitle);
            }
            else
            {
                Panel pnlFirstInfo = new Panel();
                pnlFirstInfo.Dock = DockStyle.Top;
                pnlFirstInfo.AutoSize = true;
                pnlFirstInfo.BackColor = ColPrimarySoft;
                pnlFirstInfo.Padding = new Padding(16, 12, 16, 12);
                AddBoxBorder(pnlFirstInfo, ColPrimary);

                Label lblFirstHint = new Label();
                lblFirstHint.Dock = DockStyle.Top;
                lblFirstHint.AutoSize = true;
                lblFirstHint.MaximumSize = new Size(maxTextW - 36, 0);
                lblFirstHint.ForeColor = ColText;
                lblFirstHint.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
                lblFirstHint.Text =
                    "首次啟用將建立首頁與目錄權限、套用 Windows 圖書館專用模式與瀏覽器白名單政策。\r\n" +
                    "套用完成後不會自動重新開機，會由老師自行決定何時重新啟動。";
                pnlFirstInfo.Controls.Add(lblFirstHint);
                pnlChoices.Controls.Add(pnlFirstInfo);
            }

            pnlBody.Controls.Add(pnlChoices);
            pnlBody.Controls.Add(pnlSummary);
            pnlBody.Controls.Add(sp1);
            pnlBody.Controls.Add(lblIntro);

            dlg.Controls.Add(pnlBody);
            dlg.Controls.Add(pnlFoot);
            dlg.AcceptButton = btnOk;
            dlg.CancelButton = btnCancel;

            getChoice = delegate
            {
                if (!isAlreadyEnabled) return ApplyScopeChoice.FullApply;
                if (rbHomepage != null && rbHomepage.Checked) return ApplyScopeChoice.HomepageOnly;
                if (rbWhitelist != null && rbWhitelist.Checked) return ApplyScopeChoice.WhitelistOnly;
                if (rbBoth != null && rbBoth.Checked) return ApplyScopeChoice.HomepageAndWhitelist;
                return ApplyScopeChoice.FullApply;
            };
            return dlg;
        }

        private bool ShowApplyConfirmDialog(bool isAlreadyEnabled, WhitelistSummary wlSummary, out ApplyScopeChoice choice)
        {
            choice = ApplyScopeChoice.FullApply;
            Func<ApplyScopeChoice> getChoice;
            using (Form dlg = CreateApplyConfirmDialog(isAlreadyEnabled, wlSummary, out getChoice))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    choice = getChoice();
                    return true;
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
                    lblKeepHint.Text = "會保留首頁檔案、網站按鈕、白名單與桌面捷徑，之後隨時可重新啟用。";
                    lblKeepHint.ForeColor = ColSecondary;
                }
                else
                {
                    lblKeepHint.Text = "解除成功後，將刪除首頁檔、設定檔、空白資料夾及本工具建立的桌面捷徑（不會刪除其他檔案）。";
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
            lblWarn.Text = "提醒：請勿填寫 file://*，以免開放整個本機磁碟；本機首頁已固定包含於最終清單。白名單主要限制網頁導覽，非封包防火牆。";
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

            string[][] examples = WhitelistManager.GetRuleExamples(KioskAccess.GetHomepageFileUri(_kioskDirectory));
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
            using (Form dlg = CreateDiagnosticsDialog(initialTabIndex))
            {
                dlg.ShowDialog(this);
            }
        }

        private string BuildDiagnosticsEnvText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("作業系統版本： " + _winInfo.FormatSummary() + " (" + _winInfo.SupportNote + ")");
            sb.AppendLine("OS Raw：       " + Environment.OSVersion.VersionString);
            sb.AppendLine("執行環境：     64-bit=" + Environment.Is64BitProcess + " | .NET Runtime=" + Environment.Version);
            sb.AppendLine("系統管理員：   " + (_isAdmin ? "是" : "否"));
            sb.AppendLine("系統磁碟根：   " + KioskAccess.GetSystemDriveRoot());
            sb.AppendLine("Edge 路徑：    " + (KioskAccess.FindEdgeExecutablePath() ?? "<找不到>"));
            sb.AppendLine("Kiosk 目錄：   " + _kioskDirectory + " (存在=" + Directory.Exists(_kioskDirectory) + ")");
            sb.AppendLine("首頁 URI：     " + KioskAccess.GetHomepageFileUri(_kioskDirectory));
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
            StringBuilder sb = new StringBuilder();
            string uri = KioskAccess.GetHomepageFileUri(_kioskDirectory);
            ReadControlsIntoSettings();
            string previewArgs = KioskAccess.BuildEdgeArguments(uri, _settings.IdleTimeoutMinutes, _settings.EdgeScalePercent);
            sb.AppendLine("[目前表單預計生成的 Edge 啟動參數]");
            sb.AppendLine(previewArgs);
            sb.AppendLine();

            if (_lastAccessQuery != null && !string.IsNullOrWhiteSpace(_lastAccessQuery.ConfigurationXml))
            {
                sb.AppendLine("[目前系統已套用的 Edge 啟動參數]");
                sb.AppendLine(KioskAccess.ExtractEdgeArgumentsFromXml(_lastAccessQuery.ConfigurationXml) ?? "-");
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
            confirmedRules = new List<string>();
            using (Form dlg = CreateBaseModal("確認匯入自訂網頁與白名單規則", 960, 680))
            {
                Panel pnlFoot = new Panel();
                pnlFoot.Dock = DockStyle.Bottom;
                pnlFoot.Height = 60;
                pnlFoot.BackColor = ColSubtleBg;
                pnlFoot.Padding = new Padding(22, 10, 22, 10);
                AddTopBorder(pnlFoot, ColBorder);

                Button bOk = MakePrimaryButton("確認匯入", 120, 40);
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
                lblIntro.Text = string.Format(
                    "檔案：{0}\n將原樣複製為 index.html（不改寫內容）。請勾選要加入白名單的網站規則：",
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

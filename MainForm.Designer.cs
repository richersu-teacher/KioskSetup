using System.Drawing;
using System.Windows.Forms;

namespace KioskSetup
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;
        private ToolTip toolTip;
        private ImageList rowHeightImageList;

        // Palette matching mature Windows 11 desktop aesthetic with crisp input contrast
        private static readonly Color ColAppBg = Color.FromArgb(241, 244, 248);
        private static readonly Color ColSurface = Color.White;
        private static readonly Color ColSubtleBg = Color.FromArgb(248, 250, 252);
        private static readonly Color ColBorder = Color.FromArgb(216, 222, 230);
        private static readonly Color ColBorderStrong = Color.FromArgb(182, 192, 206);
        private static readonly Color ColInputBorder = Color.FromArgb(132, 148, 168);
        private static readonly Color ColPrimary = Color.FromArgb(0, 103, 192);
        private static readonly Color ColPrimarySoft = Color.FromArgb(234, 243, 252);
        private static readonly Color ColText = Color.FromArgb(26, 32, 40);
        private static readonly Color ColSecondary = Color.FromArgb(79, 89, 102);
        private static readonly Color ColMuted = Color.FromArgb(114, 124, 138);
        private static readonly Color ColSuccess = Color.FromArgb(16, 124, 16);
        private static readonly Color ColSuccessBg = Color.FromArgb(230, 244, 234);
        private static readonly Color ColSuccessBorder = Color.FromArgb(183, 223, 193);
        private static readonly Color ColWarn = Color.FromArgb(157, 93, 0);
        private static readonly Color ColWarnBg = Color.FromArgb(255, 244, 206);
        private static readonly Color ColWarnBorder = Color.FromArgb(235, 208, 122);
        private static readonly Color ColDanger = Color.FromArgb(196, 43, 28);
        private static readonly Color ColDangerBg = Color.FromArgb(253, 231, 233);
        private static readonly Color ColDangerBorder = Color.FromArgb(245, 194, 199);

        // Top compact header
        private Panel pnlHeader;
        private Label lblAppTitle;
        private Label lblAppSubtitle;
        private Label lblAdminBadge;
        private Button btnRestartAdmin;

        // Left sidebar navigation + bottom tools & single-line latest status
        private Panel pnlSidebar;
        private Button btnNavOverview;
        private Button btnNavHomepage;
        private Button btnNavWhitelist;
        private Button btnNavSettings;
        private Panel pnlNavIndicator;
        private Button btnOpenDiagnostics;
        private Button btnOpenLogs;
        private Panel pnlLatestStatus;
        private Label lblLatestStatusDot;
        private Label lblLatestStatus;

        // Unified bottom action bar (includes integrated Marquee progress when busy)
        private Panel pnlFooter;
        private Panel pnlFooterBusyBar;
        private ProgressBar prgBusy;
        private Label lblFooterHint;
        private Button btnSaveOnly;
        private Button btnApplyUnified;
        private Font footerIdleFont;
        private Font footerBusyFont;

        // Right container: scrollable content host + 4 pages
        private Panel pnlRightShell;
        private Panel pnlContentHost;
        private Panel pageOverview;
        private Panel pageHomepage;
        private Panel pageWhitelist;
        private Panel pageSettings;

        // Page 1: Overview (with sole Uninstall button inside Status Card per teacher ruling)
        private Button btnRefreshStatus;
        private Button btnOverviewRestartAdmin;
        private Panel pnlEnvCard;
        private Panel pnlEnvHeader;
        private Label lblEnvIcon;
        private Label lblEnvHeadline;
        private Label lblEnvSummary;
        private Label lblEnvToggle;
        private Panel pnlEnvDetails;
        private Label lblEnvOsCardDesc;
        private Label lblEnvEdgeCardDesc;
        private Label lblEnvDirCardDesc;
        private LinkLabel lnkEnvDiagnostics;

        private Panel pnlStatusCard;
        private Label lblStatusIcon;
        private Label lblStatusHeadline;
        private Label lblStatusPill;
        private Label lblStatusDesc;
        private Button btnRemoveKiosk;
        private Label lblMetricName;
        private Label lblMetricIdle;
        private Label lblMetricScale;
        private Label lblMetricWhitelist;

        private Panel cardQuickHomepage;
        private Label lblQuickHomepageSummary;
        private Panel cardQuickWhitelist;
        private Label lblQuickWhitelistSummary;
        private Panel cardQuickSettings;
        private Label lblQuickSettingsSummary;

        // Page 2: Homepage Design
        private Button btnUpdateHomepage;
        private Button btnOpenKioskDir;
        private Panel pnlModeTemplateCard;
        private RadioButton rdoModeTemplate;
        private Panel pnlModeCustomCard;
        private RadioButton rdoModeCustomHtml;
        private Panel pnlModeWebsiteCard;
        private RadioButton rdoModeWebsite;
        private Label lblModeReplaceWarning;
        private Panel pnlTemplateSection;
        private Panel pnlCustomSection;
        private Panel pnlWebsiteSection;
        private Panel cardSharedAiPrompt;
        private Button btnImportWebsiteFolder;
        private Button btnImportWebsiteZip;
        private Button btnOpenWebsiteDir;
        private Button btnClearPendingWebsite;
        private Label lblWebsiteEntryPath;
        private Panel pnlWebsiteStatusBanner;
        private Label lblWebsiteStatus;
        private ListBox lstWebsiteConfirmedRules;
        private Button btnRemoveWebsiteRule;
        private TextBox txtWebsiteWarnings;

        private TextBox txtHpTitle;
        private TextBox txtHpSubtitle;
        private TextBox txtHpFooter;
        private Label lblBgInfo;
        private Button btnChooseBg;
        private Button btnClearBg;
        private Label lblLogoInfo;
        private Button btnChooseLogo;
        private Button btnClearLogo;

        private Label lblGridHint;
        private Button btnEntryAdd;
        private Button btnEntryEdit;
        private Button btnEntryDelete;
        private Button btnEntryUp;
        private Button btnEntryDown;
        private ListView lvEntries;

        private Label lblCustomHtmlStatus;
        private Button btnImportCustomHtml;
        private Button btnClearPendingCustomHtml;
        private ListBox lstCustomConfirmedRules;
        private Button btnRemoveCustomRule;
        private TextBox txtCustomWarnings;
        private Button btnCopyAiPrompt;
        private Button btnExportAiPrompt;
        private Button btnViewAiPrompt;

        // Page 3: Whitelist Management (top-to-bottom stacked: Collapsible Derived -> Manual -> Final)
        private Button btnWhitelistHelp;
        private Button btnImportWhitelistTxt;
        private Panel pnlDerivedCard;
        private Panel pnlDerivedHeader;
        private Label lblDerivedHeaderTitle;
        private Label lblDerivedCountBadge;
        private Label lblDerivedToggle;
        private Panel pnlDerivedBody;
        private ListBox lstDerivedRules;
        private Label lblManualCountBadge;
        private TextBox txtManualRules;
        private Label lblFinalCountBadge;
        private ListBox lstFinalRules;

        // Page 4: Browser & Display Settings (no duplicate uninstall entry)
        private TextBox txtDisplayName;
        private NumericUpDown numIdleMinutes;
        private ComboBox cboEdgeScale;
        private CheckBox chkDesktopShortcut;
        private Label lblDesktopPathInfo;
        private LinkLabel lnkSettingsDiagnostics;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (components != null) components.Dispose();
                if (footerIdleFont != null) footerIdleFont.Dispose();
                if (footerBusyFont != null) footerBusyFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.toolTip = new ToolTip(this.components);
            this.rowHeightImageList = new ImageList(this.components);
            this.rowHeightImageList.ImageSize = new Size(1, 32);
            this.SuspendLayout();

            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.Text = "KioskSetup — 圖書館專用瀏覽器設定工具";
            this.Size = new Size(1160, 680);
            this.MinimumSize = new Size(800, 520);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.WindowState = FormWindowState.Maximized;
            this.BackColor = ColAppBg;
            this.ForeColor = ColText;

            BuildHeader();
            BuildFooter();
            BuildSidebar();
            BuildRightShell();

            this.Controls.Add(this.pnlRightShell);
            this.Controls.Add(this.pnlSidebar);
            this.Controls.Add(this.pnlFooter);
            this.Controls.Add(this.pnlHeader);

            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private void BuildHeader()
        {
            this.pnlHeader = new Panel();
            this.pnlHeader.Dock = DockStyle.Top;
            this.pnlHeader.Height = 56;
            this.pnlHeader.BackColor = ColSurface;
            this.pnlHeader.Padding = new Padding(16, 10, 16, 10);
            AddBottomBorder(this.pnlHeader, ColBorder);

            FlowLayoutPanel flpRight = new FlowLayoutPanel();
            flpRight.Dock = DockStyle.Right;
            flpRight.AutoSize = true;
            flpRight.WrapContents = false;
            flpRight.FlowDirection = FlowDirection.RightToLeft;
            flpRight.Padding = new Padding(0, 1, 0, 0);

            this.lblAdminBadge = new Label();
            this.lblAdminBadge.Text = "檢查權限中...";
            this.lblAdminBadge.AutoSize = true;
            this.lblAdminBadge.Padding = new Padding(10, 5, 10, 5);
            this.lblAdminBadge.Margin = new Padding(8, 0, 0, 0);
            this.lblAdminBadge.BackColor = ColSuccessBg;
            this.lblAdminBadge.ForeColor = ColSuccess;
            this.lblAdminBadge.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);
            AddBoxBorder(this.lblAdminBadge, ColSuccessBorder);

            this.btnRestartAdmin = new Button();
            this.btnRestartAdmin.Text = "以管理員重啟";
            this.btnRestartAdmin.AutoSize = true;
            this.btnRestartAdmin.Padding = new Padding(8, 2, 8, 2);
            this.btnRestartAdmin.Height = 32;
            this.btnRestartAdmin.Margin = new Padding(0);
            this.btnRestartAdmin.BackColor = ColWarnBg;
            this.btnRestartAdmin.ForeColor = ColWarn;
            this.btnRestartAdmin.FlatStyle = FlatStyle.Flat;
            this.btnRestartAdmin.FlatAppearance.BorderColor = ColWarnBorder;
            this.btnRestartAdmin.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.btnRestartAdmin.Cursor = Cursors.Hand;
            this.btnRestartAdmin.Visible = false;

            flpRight.Controls.Add(this.lblAdminBadge);
            flpRight.Controls.Add(this.btnRestartAdmin);

            FlowLayoutPanel flpLeft = new FlowLayoutPanel();
            flpLeft.Dock = DockStyle.Fill;
            flpLeft.WrapContents = false;
            flpLeft.Padding = new Padding(0, 2, 0, 0);

            Label lblLogoBox = new Label();
            lblLogoBox.Text = "K";
            lblLogoBox.TextAlign = ContentAlignment.MiddleCenter;
            lblLogoBox.Size = new Size(32, 32);
            lblLogoBox.BackColor = ColPrimary;
            lblLogoBox.ForeColor = Color.White;
            lblLogoBox.Font = new Font("Segoe UI", 12.5F, FontStyle.Bold);
            lblLogoBox.Margin = new Padding(0, 0, 10, 0);

            this.lblAppTitle = new Label();
            this.lblAppTitle.Text = "KioskSetup";
            this.lblAppTitle.AutoSize = true;
            this.lblAppTitle.Font = new Font("Microsoft JhengHei UI", 13F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lblAppTitle.ForeColor = ColText;
            this.lblAppTitle.Margin = new Padding(0, 2, 10, 0);

            this.lblAppSubtitle = new Label();
            this.lblAppSubtitle.Text = "圖書館專用瀏覽器設定工具";
            this.lblAppSubtitle.AutoSize = true;
            this.lblAppSubtitle.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.lblAppSubtitle.ForeColor = ColSecondary;
            this.lblAppSubtitle.Margin = new Padding(0, 5, 0, 0);

            flpLeft.Controls.Add(lblLogoBox);
            flpLeft.Controls.Add(this.lblAppTitle);
            flpLeft.Controls.Add(this.lblAppSubtitle);

            this.pnlHeader.Controls.Add(flpLeft);
            this.pnlHeader.Controls.Add(flpRight);
        }

        private void BuildFooter()
        {
            this.footerIdleFont = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.footerBusyFont = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            this.pnlFooter = new Panel();
            this.pnlFooter.Dock = DockStyle.Bottom;
            this.pnlFooter.Height = 60;
            this.pnlFooter.BackColor = ColSurface;
            this.pnlFooter.Padding = new Padding(18, 10, 18, 10);
            AddTopBorder(this.pnlFooter, ColBorder);

            FlowLayoutPanel flpActions = new FlowLayoutPanel();
            flpActions.Dock = DockStyle.Right;
            flpActions.AutoSize = true;
            flpActions.WrapContents = false;
            flpActions.FlowDirection = FlowDirection.RightToLeft;

            this.btnApplyUnified = MakePrimaryButton("套用設定", 134, 40);
            this.btnApplyUnified.Margin = new Padding(10, 0, 0, 0);

            this.btnSaveOnly = MakeSecondaryButton("僅儲存設定", 128, 40);
            this.btnSaveOnly.Margin = new Padding(0);

            flpActions.Controls.Add(this.btnApplyUnified);
            flpActions.Controls.Add(this.btnSaveOnly);

            // Integrated Marquee progress bar on left side of footer (hidden when idle; fixed footer height)
            this.pnlFooterBusyBar = new Panel();
            this.pnlFooterBusyBar.Dock = DockStyle.Left;
            this.pnlFooterBusyBar.Width = 178;
            this.pnlFooterBusyBar.Padding = new Padding(0, 10, 14, 10);
            this.pnlFooterBusyBar.Visible = false;

            this.prgBusy = new ProgressBar();
            this.prgBusy.Style = ProgressBarStyle.Marquee;
            this.prgBusy.MarqueeAnimationSpeed = 30;
            this.prgBusy.Dock = DockStyle.Fill;
            this.pnlFooterBusyBar.Controls.Add(this.prgBusy);

            this.lblFooterHint = new Label();
            this.lblFooterHint.Dock = DockStyle.Fill;
            this.lblFooterHint.TextAlign = ContentAlignment.MiddleLeft;
            this.lblFooterHint.AutoEllipsis = true;
            this.lblFooterHint.Padding = new Padding(0, 0, 12, 0);
            this.lblFooterHint.ForeColor = ColSecondary;
            this.lblFooterHint.Font = this.footerIdleFont;
            this.lblFooterHint.Text = "日常切換模式或重匯來源選 C（或設計頁更新首頁）會同步更新首頁與白名單、不重寫 AA；首次啟用、清空後或變更瀏覽器設定請選 D。";

            this.pnlFooter.Controls.Add(this.lblFooterHint);
            this.pnlFooter.Controls.Add(this.pnlFooterBusyBar);
            this.pnlFooter.Controls.Add(flpActions);
        }

        private void BuildSidebar()
        {
            this.pnlSidebar = new Panel();
            this.pnlSidebar.Dock = DockStyle.Left;
            this.pnlSidebar.Width = 236;
            this.pnlSidebar.BackColor = ColSurface;
            AddRightBorder(this.pnlSidebar, ColBorder);

            // Bottom utility & readable 2-line latest status card
            Panel pnlSideBottom = new Panel();
            pnlSideBottom.Dock = DockStyle.Bottom;
            pnlSideBottom.Height = 186;
            pnlSideBottom.BackColor = ColSubtleBg;
            pnlSideBottom.Padding = new Padding(12, 10, 12, 10);
            AddTopBorder(pnlSideBottom, ColBorder);

            Label lblUtilTitle = new Label();
            lblUtilTitle.Text = "資訊人員與紀錄";
            lblUtilTitle.Dock = DockStyle.Top;
            lblUtilTitle.Height = 24;
            lblUtilTitle.Font = new Font("Microsoft JhengHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblUtilTitle.ForeColor = ColMuted;

            this.btnOpenDiagnostics = MakeSideUtilityButton("系統診斷與技術資訊");
            this.btnOpenDiagnostics.Dock = DockStyle.Top;

            this.btnOpenLogs = MakeSideUtilityButton("操作紀錄 (0)");
            this.btnOpenLogs.Dock = DockStyle.Top;

            this.pnlLatestStatus = new Panel();
            this.pnlLatestStatus.Dock = DockStyle.Bottom;
            this.pnlLatestStatus.Height = 62;
            this.pnlLatestStatus.BackColor = Color.FromArgb(236, 247, 239);
            this.pnlLatestStatus.Padding = new Padding(8, 8, 8, 6);
            AddBoxBorder(this.pnlLatestStatus, ColSuccessBorder);

            this.lblLatestStatusDot = new Label();
            this.lblLatestStatusDot.Text = "●";
            this.lblLatestStatusDot.Dock = DockStyle.Left;
            this.lblLatestStatusDot.Width = 22;
            this.lblLatestStatusDot.ForeColor = ColSuccess;
            this.lblLatestStatusDot.Font = new Font("Segoe UI", 13F, FontStyle.Bold);
            this.lblLatestStatusDot.TextAlign = ContentAlignment.TopCenter;
            this.lblLatestStatusDot.Padding = new Padding(0, 0, 2, 0);

            this.lblLatestStatus = new Label();
            this.lblLatestStatus.Text = "就緒";
            this.lblLatestStatus.Dock = DockStyle.Fill;
            this.lblLatestStatus.AutoEllipsis = true;
            this.lblLatestStatus.ForeColor = ColText;
            this.lblLatestStatus.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.lblLatestStatus.TextAlign = ContentAlignment.TopLeft;
            this.lblLatestStatus.Padding = new Padding(2, 2, 0, 0);

            this.pnlLatestStatus.Controls.Add(this.lblLatestStatus);
            this.pnlLatestStatus.Controls.Add(this.lblLatestStatusDot);

            pnlSideBottom.Controls.Add(this.pnlLatestStatus);
            pnlSideBottom.Controls.Add(this.btnOpenLogs);
            pnlSideBottom.Controls.Add(this.btnOpenDiagnostics);
            pnlSideBottom.Controls.Add(lblUtilTitle);

            // Top primary navigation buttons
            Panel pnlNavList = new Panel();
            pnlNavList.Dock = DockStyle.Fill;
            pnlNavList.Padding = new Padding(10, 12, 10, 10);
            pnlNavList.AutoScroll = true;

            this.pnlNavIndicator = new Panel();
            this.pnlNavIndicator.Size = new Size(4, 30);
            this.pnlNavIndicator.BackColor = ColPrimary;
            this.pnlNavIndicator.Location = new Point(10, 20);

            this.btnNavOverview = MakeNavButton("總覽與狀態", 12);
            this.btnNavHomepage = MakeNavButton("首頁設計", 62);
            this.btnNavWhitelist = MakeNavButton("白名單管理", 112);
            this.btnNavSettings = MakeNavButton("瀏覽器及畫面設定", 162);

            pnlNavList.Controls.Add(this.pnlNavIndicator);
            pnlNavList.Controls.Add(this.btnNavOverview);
            pnlNavList.Controls.Add(this.btnNavHomepage);
            pnlNavList.Controls.Add(this.btnNavWhitelist);
            pnlNavList.Controls.Add(this.btnNavSettings);
            this.pnlNavIndicator.BringToFront();

            this.pnlSidebar.Controls.Add(pnlNavList);
            this.pnlSidebar.Controls.Add(pnlSideBottom);
        }

        private void BuildRightShell()
        {
            this.pnlRightShell = new Panel();
            this.pnlRightShell.Dock = DockStyle.Fill;
            this.pnlRightShell.BackColor = ColAppBg;

            this.pnlContentHost = new Panel();
            this.pnlContentHost.Dock = DockStyle.Fill;
            this.pnlContentHost.BackColor = ColAppBg;
            this.pnlContentHost.AutoScroll = true;
            this.pnlContentHost.Padding = new Padding(20, 16, 20, 20);

            BuildOverviewPage();
            BuildHomepagePage();
            BuildWhitelistPage();
            BuildSettingsPage();

            this.pnlContentHost.Controls.Add(this.pageOverview);
            this.pnlContentHost.Controls.Add(this.pageHomepage);
            this.pnlContentHost.Controls.Add(this.pageWhitelist);
            this.pnlContentHost.Controls.Add(this.pageSettings);

            this.pnlRightShell.Controls.Add(this.pnlContentHost);
        }

        // =====================================================================
        // Page 1: Overview & Status (Sole Uninstall entry placed in Status Card)
        // =====================================================================
        private void BuildOverviewPage()
        {
            this.pageOverview = CreatePageContainer();
            TableLayoutPanel stack = CreatePageStack(5);

            // Row 0: Header + Refresh button
            Panel pnlTop = new Panel();
            pnlTop.Dock = DockStyle.Fill;
            pnlTop.AutoSize = true;
            pnlTop.Margin = new Padding(0, 0, 0, 12);

            FlowLayoutPanel flpTopRight = new FlowLayoutPanel();
            flpTopRight.Dock = DockStyle.Right;
            flpTopRight.AutoSize = true;
            flpTopRight.WrapContents = false;
            flpTopRight.FlowDirection = FlowDirection.RightToLeft;

            this.btnRefreshStatus = MakeSecondaryButton("重新檢查狀態", 142, 38);
            this.btnRefreshStatus.Margin = new Padding(8, 2, 0, 0);

            this.btnOverviewRestartAdmin = MakeSecondaryButton("以管理員重啟", 136, 38);
            this.btnOverviewRestartAdmin.BackColor = ColWarnBg;
            this.btnOverviewRestartAdmin.ForeColor = ColWarn;
            this.btnOverviewRestartAdmin.FlatAppearance.BorderColor = ColWarnBorder;
            this.btnOverviewRestartAdmin.Margin = new Padding(0, 2, 0, 0);
            this.btnOverviewRestartAdmin.Visible = false;

            flpTopRight.Controls.Add(this.btnRefreshStatus);
            flpTopRight.Controls.Add(this.btnOverviewRestartAdmin);

            pnlTop.Controls.Add(CreatePageTitleBlock("總覽與狀態", "查看這台電腦目前的圖書館專用模式狀態與常用設定。"));
            pnlTop.Controls.Add(flpTopRight);
            stack.Controls.Add(pnlTop, 0, 0);

            // Row 1: Collapsible single-row environment check bar (collapsed by default)
            this.pnlEnvCard = new Panel();
            this.pnlEnvCard.Dock = DockStyle.Fill;
            this.pnlEnvCard.AutoSize = true;
            this.pnlEnvCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            this.pnlEnvCard.BackColor = ColSurface;
            this.pnlEnvCard.Margin = new Padding(0, 0, 0, 14);
            AddBoxBorder(this.pnlEnvCard, ColSuccessBorder);

            this.pnlEnvHeader = new Panel();
            this.pnlEnvHeader.Dock = DockStyle.Top;
            this.pnlEnvHeader.Height = 46;
            this.pnlEnvHeader.BackColor = ColSuccessBg;
            this.pnlEnvHeader.Padding = new Padding(14, 10, 14, 10);
            this.pnlEnvHeader.Cursor = Cursors.Hand;

            this.lblEnvToggle = new Label();
            this.lblEnvToggle.Text = "展開細節 ▾";
            this.lblEnvToggle.Dock = DockStyle.Right;
            this.lblEnvToggle.AutoSize = true;
            this.lblEnvToggle.TextAlign = ContentAlignment.MiddleRight;
            this.lblEnvToggle.ForeColor = ColPrimary;
            this.lblEnvToggle.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lblEnvToggle.Cursor = Cursors.Hand;

            FlowLayoutPanel flpEnvLeft = new FlowLayoutPanel();
            flpEnvLeft.Dock = DockStyle.Fill;
            flpEnvLeft.WrapContents = false;
            flpEnvLeft.Cursor = Cursors.Hand;

            this.lblEnvIcon = new Label();
            this.lblEnvIcon.Text = "✓";
            this.lblEnvIcon.TextAlign = ContentAlignment.MiddleCenter;
            this.lblEnvIcon.Size = new Size(24, 24);
            this.lblEnvIcon.BackColor = ColSuccess;
            this.lblEnvIcon.ForeColor = Color.White;
            this.lblEnvIcon.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            this.lblEnvIcon.Margin = new Padding(0, 1, 10, 0);
            this.lblEnvIcon.Cursor = Cursors.Hand;

            this.lblEnvHeadline = new Label();
            this.lblEnvHeadline.Text = "正在檢查本機環境...";
            this.lblEnvHeadline.AutoSize = true;
            this.lblEnvHeadline.ForeColor = ColSuccess;
            this.lblEnvHeadline.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lblEnvHeadline.Margin = new Padding(0, 1, 10, 0);
            this.lblEnvHeadline.Cursor = Cursors.Hand;

            this.lblEnvSummary = new Label();
            this.lblEnvSummary.Text = "";
            this.lblEnvSummary.AutoSize = true;
            this.lblEnvSummary.ForeColor = ColSecondary;
            this.lblEnvSummary.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.lblEnvSummary.Margin = new Padding(0, 3, 0, 0);
            this.lblEnvSummary.Cursor = Cursors.Hand;

            flpEnvLeft.Controls.Add(this.lblEnvIcon);
            flpEnvLeft.Controls.Add(this.lblEnvHeadline);
            flpEnvLeft.Controls.Add(this.lblEnvSummary);

            this.pnlEnvHeader.Controls.Add(flpEnvLeft);
            this.pnlEnvHeader.Controls.Add(this.lblEnvToggle);

            // Collapsible body
            this.pnlEnvDetails = new Panel();
            this.pnlEnvDetails.Dock = DockStyle.Top;
            this.pnlEnvDetails.AutoSize = true;
            this.pnlEnvDetails.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            this.pnlEnvDetails.BackColor = ColSurface;
            this.pnlEnvDetails.Padding = new Padding(14, 12, 14, 10);
            this.pnlEnvDetails.Visible = false;
            AddTopBorder(this.pnlEnvDetails, ColBorder);

            TableLayoutPanel tlpEnvItems = new TableLayoutPanel();
            tlpEnvItems.Dock = DockStyle.Top;
            tlpEnvItems.ColumnCount = 3;
            tlpEnvItems.RowCount = 1;
            tlpEnvItems.Height = 78;
            tlpEnvItems.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tlpEnvItems.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tlpEnvItems.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            tlpEnvItems.Controls.Add(CreateEnvMiniCard("Windows 系統", out this.lblEnvOsCardDesc, new Padding(0, 0, 8, 0)), 0, 0);
            tlpEnvItems.Controls.Add(CreateEnvMiniCard("Microsoft Edge 瀏覽器", out this.lblEnvEdgeCardDesc, new Padding(4, 0, 4, 0)), 1, 0);
            tlpEnvItems.Controls.Add(CreateEnvMiniCard("首頁存放資料夾", out this.lblEnvDirCardDesc, new Padding(8, 0, 0, 0)), 2, 0);

            Panel pnlEnvLinkRow = new Panel();
            pnlEnvLinkRow.Dock = DockStyle.Top;
            pnlEnvLinkRow.Height = 28;
            pnlEnvLinkRow.Padding = new Padding(0, 6, 0, 0);

            this.lnkEnvDiagnostics = new LinkLabel();
            this.lnkEnvDiagnostics.Text = "檢視系統診斷與技術資訊 →";
            this.lnkEnvDiagnostics.AutoSize = true;
            this.lnkEnvDiagnostics.Dock = DockStyle.Right;
            this.lnkEnvDiagnostics.LinkColor = ColPrimary;
            this.lnkEnvDiagnostics.LinkBehavior = LinkBehavior.HoverUnderline;
            this.lnkEnvDiagnostics.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);
            pnlEnvLinkRow.Controls.Add(this.lnkEnvDiagnostics);

            this.pnlEnvDetails.Controls.Add(pnlEnvLinkRow);
            this.pnlEnvDetails.Controls.Add(tlpEnvItems);

            this.pnlEnvCard.Controls.Add(this.pnlEnvDetails);
            this.pnlEnvCard.Controls.Add(this.pnlEnvHeader);
            stack.Controls.Add(this.pnlEnvCard, 0, 1);

            // Row 2: Compact Live Kiosk Status Card + Sole Uninstall Entry + 4 Metrics
            this.pnlStatusCard = CreateCardPanel(new Padding(18, 16, 18, 16));
            this.pnlStatusCard.Margin = new Padding(0, 0, 0, 14);

            TableLayoutPanel tlpStatusHead = new TableLayoutPanel();
            tlpStatusHead.Dock = DockStyle.Top;
            tlpStatusHead.AutoSize = true;
            tlpStatusHead.ColumnCount = 3;
            tlpStatusHead.RowCount = 1;
            tlpStatusHead.Padding = new Padding(0, 0, 0, 12);
            tlpStatusHead.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54F));
            tlpStatusHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tlpStatusHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            this.lblStatusIcon = new Label();
            this.lblStatusIcon.Text = "•";
            this.lblStatusIcon.TextAlign = ContentAlignment.MiddleCenter;
            this.lblStatusIcon.Size = new Size(44, 44);
            this.lblStatusIcon.Margin = new Padding(0, 2, 10, 0);
            this.lblStatusIcon.BackColor = ColSubtleBg;
            this.lblStatusIcon.ForeColor = ColSecondary;
            this.lblStatusIcon.Font = new Font("Segoe UI", 15F, FontStyle.Bold);
            AddBoxBorder(this.lblStatusIcon, ColBorder);

            TableLayoutPanel tlpStatusMid = new TableLayoutPanel();
            tlpStatusMid.Dock = DockStyle.Fill;
            tlpStatusMid.AutoSize = true;
            tlpStatusMid.ColumnCount = 1;
            tlpStatusMid.RowCount = 2;
            tlpStatusMid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            FlowLayoutPanel flpHeadline = new FlowLayoutPanel();
            flpHeadline.Dock = DockStyle.Fill;
            flpHeadline.AutoSize = true;
            flpHeadline.WrapContents = true;

            this.lblStatusHeadline = new Label();
            this.lblStatusHeadline.Text = "正在檢查目前狀態……";
            this.lblStatusHeadline.AutoSize = true;
            this.lblStatusHeadline.Font = new Font("Microsoft JhengHei UI", 13F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lblStatusHeadline.ForeColor = ColText;
            this.lblStatusHeadline.Margin = new Padding(0, 0, 10, 2);

            this.lblStatusPill = new Label();
            this.lblStatusPill.Text = "檢查中";
            this.lblStatusPill.AutoSize = true;
            this.lblStatusPill.Padding = new Padding(9, 3, 9, 3);
            this.lblStatusPill.Margin = new Padding(0, 2, 0, 0);
            this.lblStatusPill.BackColor = ColSubtleBg;
            this.lblStatusPill.ForeColor = ColSecondary;
            this.lblStatusPill.Font = new Font("Microsoft JhengHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            AddBoxBorder(this.lblStatusPill, ColBorder);

            flpHeadline.Controls.Add(this.lblStatusHeadline);
            flpHeadline.Controls.Add(this.lblStatusPill);

            this.lblStatusDesc = new Label();
            this.lblStatusDesc.Dock = DockStyle.Fill;
            this.lblStatusDesc.AutoSize = true;
            this.lblStatusDesc.ForeColor = ColSecondary;
            this.lblStatusDesc.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.lblStatusDesc.Padding = new Padding(0, 4, 0, 0);
            this.lblStatusDesc.Text = "系統會查詢這台電腦目前的專用模式狀態。";

            tlpStatusMid.Controls.Add(flpHeadline, 0, 0);
            tlpStatusMid.Controls.Add(this.lblStatusDesc, 0, 1);

            // Sole Uninstall Entry (moved back to Overview Status Card per teacher ruling!)
            this.btnRemoveKiosk = new Button();
            this.btnRemoveKiosk.Text = "解除專用模式";
            this.btnRemoveKiosk.Size = new Size(144, 40);
            this.btnRemoveKiosk.Margin = new Padding(12, 2, 0, 0);
            this.btnRemoveKiosk.BackColor = ColDangerBg;
            this.btnRemoveKiosk.ForeColor = ColDanger;
            this.btnRemoveKiosk.FlatStyle = FlatStyle.Flat;
            this.btnRemoveKiosk.FlatAppearance.BorderColor = ColDangerBorder;
            this.btnRemoveKiosk.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.btnRemoveKiosk.Cursor = Cursors.Hand;
            this.btnRemoveKiosk.Enabled = false;

            tlpStatusHead.Controls.Add(this.lblStatusIcon, 0, 0);
            tlpStatusHead.Controls.Add(tlpStatusMid, 1, 0);
            tlpStatusHead.Controls.Add(this.btnRemoveKiosk, 2, 0);

            // 4 Compact Metric Tiles
            TableLayoutPanel tlpMetrics = new TableLayoutPanel();
            tlpMetrics.Dock = DockStyle.Top;
            tlpMetrics.ColumnCount = 4;
            tlpMetrics.RowCount = 1;
            tlpMetrics.Height = 76;
            tlpMetrics.Padding = new Padding(0, 12, 0, 0);
            AddTopBorder(tlpMetrics, ColBorder);
            for (int i = 0; i < 4; i++)
            {
                tlpMetrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            }
            tlpMetrics.Controls.Add(CreateMetricTile("開機登入名稱", out this.lblMetricName, new Padding(0, 0, 8, 0)), 0, 0);
            tlpMetrics.Controls.Add(CreateMetricTile("閒置自動重設", out this.lblMetricIdle, new Padding(4, 0, 4, 0)), 1, 0);
            tlpMetrics.Controls.Add(CreateMetricTile("畫面顯示比例", out this.lblMetricScale, new Padding(4, 0, 4, 0)), 2, 0);
            tlpMetrics.Controls.Add(CreateMetricTile("允許開啟網站", out this.lblMetricWhitelist, new Padding(8, 0, 0, 0)), 3, 0);

            this.pnlStatusCard.Controls.Add(tlpMetrics);
            this.pnlStatusCard.Controls.Add(tlpStatusHead);
            stack.Controls.Add(this.pnlStatusCard, 0, 2);

            // Row 3: Prominent full-logout reminder banner
            Panel pnlLogoutReminder = new Panel();
            pnlLogoutReminder.Dock = DockStyle.Fill;
            pnlLogoutReminder.AutoSize = true;
            pnlLogoutReminder.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pnlLogoutReminder.BackColor = ColWarnBg;
            pnlLogoutReminder.Padding = new Padding(14, 10, 14, 10);
            pnlLogoutReminder.Margin = new Padding(0, 0, 0, 14);
            AddBoxBorder(pnlLogoutReminder, ColWarnBorder);

            Label lblLogoutReminder = new Label();
            lblLogoutReminder.Dock = DockStyle.Top;
            lblLogoutReminder.AutoSize = true;
            lblLogoutReminder.ForeColor = ColWarn;
            lblLogoutReminder.Font = new Font("Microsoft JhengHei UI", 10.25F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblLogoutReminder.Text = "操作提醒：進行 Kiosk 設定、更新或解除前，強烈建議先完整登出 Kiosk 帳號，而非僅切換使用者。";
            pnlLogoutReminder.Controls.Add(lblLogoutReminder);
            stack.Controls.Add(pnlLogoutReminder, 0, 3);

            // Row 4: Quick-jump configuration summary cards
            Panel pnlQuickSection = new Panel();
            pnlQuickSection.Dock = DockStyle.Fill;
            pnlQuickSection.AutoSize = true;

            Label lblQuickTitle = new Label();
            lblQuickTitle.Text = "目前設定項目（點擊可直接修改）";
            lblQuickTitle.Dock = DockStyle.Top;
            lblQuickTitle.Height = 30;
            lblQuickTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblQuickTitle.ForeColor = ColText;

            TableLayoutPanel tlpQuick = new TableLayoutPanel();
            tlpQuick.Dock = DockStyle.Top;
            tlpQuick.ColumnCount = 3;
            tlpQuick.RowCount = 1;
            tlpQuick.Height = 104;
            tlpQuick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tlpQuick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tlpQuick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));

            this.cardQuickHomepage = CreateQuickCard("首頁設計", "標題、圖片、按鈕或匯入網頁", out this.lblQuickHomepageSummary, new Padding(0, 0, 8, 0));
            this.cardQuickWhitelist = CreateQuickCard("白名單管理", "查看與補充允許開啟的網站", out this.lblQuickWhitelistSummary, new Padding(4, 0, 4, 0));
            this.cardQuickSettings = CreateQuickCard("瀏覽器及畫面設定", "登入名稱、重設時間、縮放與捷徑", out this.lblQuickSettingsSummary, new Padding(8, 0, 0, 0));

            tlpQuick.Controls.Add(this.cardQuickHomepage, 0, 0);
            tlpQuick.Controls.Add(this.cardQuickWhitelist, 1, 0);
            tlpQuick.Controls.Add(this.cardQuickSettings, 2, 0);

            pnlQuickSection.Controls.Add(tlpQuick);
            pnlQuickSection.Controls.Add(lblQuickTitle);
            stack.Controls.Add(pnlQuickSection, 0, 4);

            this.pageOverview.Controls.Add(stack);
        }

        // =====================================================================
        // Page 2: Homepage Design (Compact Mode Cards, Larger Inputs & 32px Rows)
        // =====================================================================
        private void BuildHomepagePage()
        {
            this.pageHomepage = CreatePageContainer();
            this.pageHomepage.Visible = false;
            TableLayoutPanel stack = CreatePageStack(5);

            // Row 0: Title + Update homepage & open folder buttons + guidance
            Panel pnlTop = new Panel();
            pnlTop.Dock = DockStyle.Fill;
            pnlTop.AutoSize = true;
            pnlTop.Margin = new Padding(0, 0, 0, 12);

            FlowLayoutPanel flpRight = new FlowLayoutPanel();
            flpRight.Dock = DockStyle.Right;
            flpRight.AutoSize = true;
            flpRight.WrapContents = false;
            flpRight.FlowDirection = FlowDirection.RightToLeft;

            this.btnOpenKioskDir = MakeSecondaryButton("開啟首頁資料夾", 148, 38);
            this.btnOpenKioskDir.Margin = new Padding(8, 2, 0, 0);

            this.btnUpdateHomepage = MakePrimaryButton("更新首頁", 116, 38);
            this.btnUpdateHomepage.Margin = new Padding(0, 2, 0, 0);

            flpRight.Controls.Add(this.btnOpenKioskDir);
            flpRight.Controls.Add(this.btnUpdateHomepage);

            pnlTop.Controls.Add(CreatePageTitleBlock("首頁設計", "可選擇內建範本、自訂 HTML 或完整本地網站；更新後可開啟資料夾查看。"));
            pnlTop.Controls.Add(flpRight);
            stack.Controls.Add(pnlTop, 0, 0);

            // Row 1: Compact Mode Selector Card (3 mutually exclusive homepage sources)
            Panel pnlModeCard = CreateCardPanel(new Padding(14, 10, 14, 10));
            pnlModeCard.AutoSize = false;
            pnlModeCard.Height = 68;
            pnlModeCard.Margin = new Padding(0, 0, 0, 12);

            TableLayoutPanel tlpModes = new TableLayoutPanel();
            tlpModes.Dock = DockStyle.Fill;
            tlpModes.ColumnCount = 3;
            tlpModes.RowCount = 1;
            tlpModes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tlpModes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tlpModes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            tlpModes.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            this.pnlModeTemplateCard = CreateCompactModeCard("內建範本（推薦）", true, out this.rdoModeTemplate, new Padding(0, 0, 6, 0));
            this.pnlModeCustomCard = CreateCompactModeCard("匯入自訂網頁 (HTML)", false, out this.rdoModeCustomHtml, new Padding(4, 0, 4, 0));
            this.pnlModeWebsiteCard = CreateCompactModeCard("完整本地網站", false, out this.rdoModeWebsite, new Padding(6, 0, 0, 0));

            tlpModes.Controls.Add(this.pnlModeTemplateCard, 0, 0);
            tlpModes.Controls.Add(this.pnlModeCustomCard, 1, 0);
            tlpModes.Controls.Add(this.pnlModeWebsiteCard, 2, 0);

            pnlModeCard.Controls.Add(tlpModes);
            stack.Controls.Add(pnlModeCard, 0, 1);

            // Row 2: Permanent red replacement warning directly below the 3 mode options (never hides)
            Panel pnlReplaceWarn = new Panel();
            pnlReplaceWarn.Dock = DockStyle.Fill;
            pnlReplaceWarn.AutoSize = true;
            pnlReplaceWarn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pnlReplaceWarn.BackColor = ColDangerBg;
            pnlReplaceWarn.Padding = new Padding(14, 9, 14, 9);
            pnlReplaceWarn.Margin = new Padding(0, 0, 0, 12);
            AddBoxBorder(pnlReplaceWarn, ColDangerBorder);

            this.lblModeReplaceWarning = new Label();
            this.lblModeReplaceWarning.Dock = DockStyle.Top;
            this.lblModeReplaceWarning.AutoSize = true;
            this.lblModeReplaceWarning.ForeColor = ColDanger;
            this.lblModeReplaceWarning.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lblModeReplaceWarning.Text = "切換首頁模式或重新匯入首頁來源時，將清除 website 內所有原有檔案，請先自行備份。";
            pnlReplaceWarn.Controls.Add(this.lblModeReplaceWarning);
            stack.Controls.Add(pnlReplaceWarn, 0, 2);

            // Row 3: Mode body container
            Panel pnlModeBody = new Panel();
            pnlModeBody.Dock = DockStyle.Fill;
            pnlModeBody.AutoSize = true;

            // --- Built-in Template Section ---
            this.pnlTemplateSection = new Panel();
            this.pnlTemplateSection.Dock = DockStyle.Top;
            this.pnlTemplateSection.AutoSize = true;

            Panel cardMeta = CreateCardPanel(new Padding(16, 12, 16, 14));

            TableLayoutPanel tlpMeta = new TableLayoutPanel();
            tlpMeta.Dock = DockStyle.Top;
            tlpMeta.AutoSize = true;
            tlpMeta.ColumnCount = 2;
            tlpMeta.RowCount = 4;
            tlpMeta.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tlpMeta.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

            Label lblMetaHead = new Label();
            lblMetaHead.Text = "版面文字與圖片";
            lblMetaHead.AutoSize = true;
            lblMetaHead.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblMetaHead.Margin = new Padding(0, 0, 0, 8);
            tlpMeta.SetColumnSpan(lblMetaHead, 2);
            tlpMeta.Controls.Add(lblMetaHead, 0, 0);

            tlpMeta.Controls.Add(CreateCrispLabeledInput("首頁主標題", out this.txtHpTitle, new Padding(0, 0, 10, 8)), 0, 1);
            tlpMeta.Controls.Add(CreateCrispLabeledInput("副標題說明", out this.txtHpSubtitle, new Padding(10, 0, 0, 8)), 1, 1);

            Panel pnlFooterField = CreateCrispLabeledInput("頁尾提示文字", out this.txtHpFooter, new Padding(0, 0, 0, 10));
            tlpMeta.SetColumnSpan(pnlFooterField, 2);
            tlpMeta.Controls.Add(pnlFooterField, 0, 2);

            tlpMeta.Controls.Add(CreateAssetPickerCard("背景圖片", out this.lblBgInfo, out this.btnChooseBg, out this.btnClearBg, new Padding(0, 0, 10, 0)), 0, 3);
            tlpMeta.Controls.Add(CreateAssetPickerCard("校徽 / Logo 圖片", out this.lblLogoInfo, out this.btnChooseLogo, out this.btnClearLogo, new Padding(10, 0, 0, 0)), 1, 3);

            cardMeta.Controls.Add(tlpMeta);

            // Card B: Site Entries List (Larger buttons + 32px ListView row height)
            Panel cardEntries = CreateCardPanel(new Padding(16, 12, 16, 14));

            Panel pnlEntriesHeader = new Panel();
            pnlEntriesHeader.Dock = DockStyle.Top;
            pnlEntriesHeader.Height = 48;

            FlowLayoutPanel flpEntryTools = new FlowLayoutPanel();
            flpEntryTools.Dock = DockStyle.Right;
            flpEntryTools.AutoSize = true;
            flpEntryTools.WrapContents = false;
            flpEntryTools.FlowDirection = FlowDirection.RightToLeft;
            flpEntryTools.Padding = new Padding(0, 4, 0, 0);

            this.btnEntryAdd = MakePrimaryButton("+ 新增網站按鈕", 142, 36);
            this.btnEntryAdd.Margin = new Padding(8, 0, 0, 0);
            this.btnEntryDown = MakeSecondaryButton("下移 ↓", 76, 36);
            this.btnEntryDown.Margin = new Padding(6, 0, 0, 0);
            this.btnEntryUp = MakeSecondaryButton("上移 ↑", 76, 36);
            this.btnEntryUp.Margin = new Padding(6, 0, 0, 0);
            this.btnEntryDelete = MakeSecondaryButton("刪除", 68, 36);
            this.btnEntryDelete.ForeColor = ColDanger;
            this.btnEntryDelete.Margin = new Padding(6, 0, 0, 0);
            this.btnEntryEdit = MakeSecondaryButton("編輯", 68, 36);
            this.btnEntryEdit.Margin = new Padding(0);

            flpEntryTools.Controls.Add(this.btnEntryAdd);
            flpEntryTools.Controls.Add(this.btnEntryDown);
            flpEntryTools.Controls.Add(this.btnEntryUp);
            flpEntryTools.Controls.Add(this.btnEntryDelete);
            flpEntryTools.Controls.Add(this.btnEntryEdit);

            Panel pnlEntriesTitles = new Panel();
            pnlEntriesTitles.Dock = DockStyle.Fill;

            Label lblEntriesTitle = new Label();
            lblEntriesTitle.Text = "網站按鈕清單";
            lblEntriesTitle.Dock = DockStyle.Top;
            lblEntriesTitle.Height = 24;
            lblEntriesTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            this.lblGridHint = new Label();
            this.lblGridHint.Text = "目前 1 個按鈕（寬螢幕 1 欄自動排版）";
            this.lblGridHint.Dock = DockStyle.Top;
            this.lblGridHint.Height = 22;
            this.lblGridHint.AutoEllipsis = true;
            this.lblGridHint.ForeColor = ColSecondary;
            this.lblGridHint.Font = new Font("Microsoft JhengHei UI", 9.75F, FontStyle.Regular, GraphicsUnit.Point, 136);

            pnlEntriesTitles.Controls.Add(this.lblGridHint);
            pnlEntriesTitles.Controls.Add(lblEntriesTitle);
            pnlEntriesHeader.Controls.Add(pnlEntriesTitles);
            pnlEntriesHeader.Controls.Add(flpEntryTools);

            this.lvEntries = new ListView();
            this.lvEntries.Dock = DockStyle.Top;
            this.lvEntries.Height = 260;
            this.lvEntries.View = View.Details;
            this.lvEntries.FullRowSelect = true;
            this.lvEntries.GridLines = true;
            this.lvEntries.MultiSelect = false;
            this.lvEntries.HideSelection = false;
            this.lvEntries.BorderStyle = BorderStyle.FixedSingle;
            this.lvEntries.SmallImageList = this.rowHeightImageList;
            this.lvEntries.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.lvEntries.Columns.Add("順序", 72);
            this.lvEntries.Columns.Add("網站名稱", 220);
            this.lvEntries.Columns.Add("網站網址", 440);
            this.lvEntries.Columns.Add("按鈕圖示", 170);
            this.lvEntries.Columns.Add("按鈕配色", 118);

            Panel spEntries = new Panel();
            spEntries.Dock = DockStyle.Top;
            spEntries.Height = 8;

            cardEntries.Controls.Add(this.lvEntries);
            cardEntries.Controls.Add(spEntries);
            cardEntries.Controls.Add(pnlEntriesHeader);

            Panel spTpl = new Panel();
            spTpl.Dock = DockStyle.Top;
            spTpl.Height = 12;

            this.pnlTemplateSection.Controls.Add(cardEntries);
            this.pnlTemplateSection.Controls.Add(spTpl);
            this.pnlTemplateSection.Controls.Add(cardMeta);

            // --- Custom HTML Section ---
            this.pnlCustomSection = new Panel();
            this.pnlCustomSection.Dock = DockStyle.Top;
            this.pnlCustomSection.AutoSize = true;
            this.pnlCustomSection.Visible = false;

            Panel cardImport = CreateCardPanel(new Padding(16, 14, 16, 14));

            Panel pnlImpBar = new Panel();
            pnlImpBar.Dock = DockStyle.Top;
            pnlImpBar.Height = 52;
            pnlImpBar.BackColor = ColSubtleBg;
            pnlImpBar.Padding = new Padding(12, 7, 12, 7);
            AddBoxBorder(pnlImpBar, ColInputBorder);

            FlowLayoutPanel flpCustomBtns = new FlowLayoutPanel();
            flpCustomBtns.Dock = DockStyle.Right;
            flpCustomBtns.AutoSize = true;
            flpCustomBtns.WrapContents = false;
            flpCustomBtns.FlowDirection = FlowDirection.RightToLeft;

            this.btnImportCustomHtml = MakePrimaryButton("選擇網頁檔...", 146, 36);
            this.btnImportCustomHtml.Margin = new Padding(8, 0, 0, 0);

            this.btnClearPendingCustomHtml = MakeSecondaryButton("取消暫選檔案", 124, 36);
            this.btnClearPendingCustomHtml.Margin = new Padding(0);
            this.btnClearPendingCustomHtml.Visible = false;

            flpCustomBtns.Controls.Add(this.btnImportCustomHtml);
            flpCustomBtns.Controls.Add(this.btnClearPendingCustomHtml);

            this.lblCustomHtmlStatus = new Label();
            this.lblCustomHtmlStatus.Dock = DockStyle.Fill;
            this.lblCustomHtmlStatus.TextAlign = ContentAlignment.MiddleLeft;
            this.lblCustomHtmlStatus.AutoEllipsis = true;
            this.lblCustomHtmlStatus.ForeColor = ColText;
            this.lblCustomHtmlStatus.Text = "尚未選擇自訂網頁檔。請選擇單一 .html 檔案（更新後將部署為 website\\index.html）。";

            pnlImpBar.Controls.Add(this.lblCustomHtmlStatus);
            pnlImpBar.Controls.Add(flpCustomBtns);

            TableLayoutPanel tlpCustomBody = new TableLayoutPanel();
            tlpCustomBody.Dock = DockStyle.Top;
            tlpCustomBody.ColumnCount = 2;
            tlpCustomBody.RowCount = 2;
            tlpCustomBody.Height = 200;
            tlpCustomBody.Padding = new Padding(0, 12, 0, 0);
            tlpCustomBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tlpCustomBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tlpCustomBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            tlpCustomBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel pnlRuleHead = new Panel();
            pnlRuleHead.Dock = DockStyle.Fill;
            pnlRuleHead.Margin = new Padding(0, 0, 8, 0);
            Label lblConfTitle = new Label();
            lblConfTitle.Text = "已確認的候選白名單規則";
            lblConfTitle.AutoSize = true;
            lblConfTitle.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblConfTitle.Location = new Point(0, 4);
            this.btnRemoveCustomRule = MakeSecondaryButton("移除選取", 90, 28);
            this.btnRemoveCustomRule.Dock = DockStyle.Right;
            pnlRuleHead.Controls.Add(lblConfTitle);
            pnlRuleHead.Controls.Add(this.btnRemoveCustomRule);

            Label lblWarnTitle = new Label();
            lblWarnTitle.Text = "外部／相對資源簡易提示";
            lblWarnTitle.Dock = DockStyle.Fill;
            lblWarnTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblWarnTitle.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblWarnTitle.Margin = new Padding(8, 0, 0, 0);

            this.lstCustomConfirmedRules = new ListBox();
            this.lstCustomConfirmedRules.Dock = DockStyle.Fill;
            this.lstCustomConfirmedRules.Margin = new Padding(0, 4, 8, 0);
            this.lstCustomConfirmedRules.Font = new Font("Consolas", 10.5F);
            this.lstCustomConfirmedRules.IntegralHeight = false;

            this.txtCustomWarnings = new TextBox();
            this.txtCustomWarnings.Dock = DockStyle.Fill;
            this.txtCustomWarnings.Margin = new Padding(8, 4, 0, 0);
            this.txtCustomWarnings.Multiline = true;
            this.txtCustomWarnings.ReadOnly = true;
            this.txtCustomWarnings.ScrollBars = ScrollBars.Vertical;
            this.txtCustomWarnings.BackColor = ColSubtleBg;
            this.txtCustomWarnings.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.txtCustomWarnings.Text = "匯入後將列出靜態檢查到的外部或相對資源引用提示（不分析動態 JavaScript）。";

            tlpCustomBody.Controls.Add(pnlRuleHead, 0, 0);
            tlpCustomBody.Controls.Add(lblWarnTitle, 1, 0);
            tlpCustomBody.Controls.Add(this.lstCustomConfirmedRules, 0, 1);
            tlpCustomBody.Controls.Add(this.txtCustomWarnings, 1, 1);

            Label lblImportTitle = new Label();
            lblImportTitle.Text = "匯入自訂首頁網頁 (.html)";
            lblImportTitle.Dock = DockStyle.Top;
            lblImportTitle.Height = 28;
            lblImportTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            cardImport.Controls.Add(tlpCustomBody);
            cardImport.Controls.Add(pnlImpBar);
            cardImport.Controls.Add(lblImportTitle);

            this.pnlCustomSection.Controls.Add(cardImport);

            // --- Complete Local Website Section ---
            this.pnlWebsiteSection = new Panel();
            this.pnlWebsiteSection.Dock = DockStyle.Top;
            this.pnlWebsiteSection.AutoSize = true;
            this.pnlWebsiteSection.Visible = false;

            Panel cardWebsite = CreateCardPanel(new Padding(16, 14, 16, 16));

            Label lblWebsiteTitle = new Label();
            lblWebsiteTitle.Text = "匯入完整本地網站（資料夾／ZIP）";
            lblWebsiteTitle.Dock = DockStyle.Top;
            lblWebsiteTitle.Height = 28;
            lblWebsiteTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            FlowLayoutPanel flpWebsiteBtns = new FlowLayoutPanel();
            flpWebsiteBtns.Dock = DockStyle.Top;
            flpWebsiteBtns.AutoSize = true;
            flpWebsiteBtns.WrapContents = true;
            flpWebsiteBtns.Padding = new Padding(0, 8, 0, 10);

            this.btnImportWebsiteFolder = MakePrimaryButton("匯入網站資料夾...", 164, 38);
            this.btnImportWebsiteFolder.Margin = new Padding(0, 0, 10, 4);

            this.btnImportWebsiteZip = MakePrimaryButton("匯入 ZIP...", 132, 38);
            this.btnImportWebsiteZip.Margin = new Padding(0, 0, 10, 4);

            this.btnOpenWebsiteDir = MakeSecondaryButton("開啟網站資料夾", 148, 38);
            this.btnOpenWebsiteDir.Margin = new Padding(0, 0, 10, 4);
            this.btnOpenWebsiteDir.Enabled = false;

            this.btnClearPendingWebsite = MakeSecondaryButton("取消暫選來源", 132, 38);
            this.btnClearPendingWebsite.Margin = new Padding(0, 0, 0, 4);
            this.btnClearPendingWebsite.Visible = false;

            flpWebsiteBtns.Controls.Add(this.btnImportWebsiteFolder);
            flpWebsiteBtns.Controls.Add(this.btnImportWebsiteZip);
            flpWebsiteBtns.Controls.Add(this.btnOpenWebsiteDir);
            flpWebsiteBtns.Controls.Add(this.btnClearPendingWebsite);

            this.lblWebsiteEntryPath = new Label();
            this.lblWebsiteEntryPath.Text = "入口：website\\index.html（目錄白名單將自動放行整個 website 資料夾）";
            this.lblWebsiteEntryPath.Dock = DockStyle.Top;
            this.lblWebsiteEntryPath.AutoSize = true;
            this.lblWebsiteEntryPath.Padding = new Padding(0, 0, 0, 10);
            this.lblWebsiteEntryPath.ForeColor = ColSecondary;
            this.lblWebsiteEntryPath.Font = new Font("Microsoft JhengHei UI", 10.25F, FontStyle.Regular, GraphicsUnit.Point, 136);

            this.pnlWebsiteStatusBanner = new Panel();
            this.pnlWebsiteStatusBanner.Dock = DockStyle.Top;
            this.pnlWebsiteStatusBanner.AutoSize = true;
            this.pnlWebsiteStatusBanner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            this.pnlWebsiteStatusBanner.BackColor = ColSubtleBg;
            this.pnlWebsiteStatusBanner.Padding = new Padding(14, 12, 14, 12);
            AddBoxBorder(this.pnlWebsiteStatusBanner, ColInputBorder);

            this.lblWebsiteStatus = new Label();
            this.lblWebsiteStatus.Dock = DockStyle.Top;
            this.lblWebsiteStatus.AutoSize = true;
            this.lblWebsiteStatus.ForeColor = ColText;
            this.lblWebsiteStatus.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.lblWebsiteStatus.Text = "尚未匯入本地網站。請選擇包含 index.html 的網站資料夾，或 ZIP 壓縮檔。";
            this.pnlWebsiteStatusBanner.Controls.Add(this.lblWebsiteStatus);

            TableLayoutPanel tlpWebsiteBody = new TableLayoutPanel();
            tlpWebsiteBody.Dock = DockStyle.Top;
            tlpWebsiteBody.ColumnCount = 2;
            tlpWebsiteBody.RowCount = 2;
            tlpWebsiteBody.Height = 186;
            tlpWebsiteBody.Padding = new Padding(0, 12, 0, 0);
            tlpWebsiteBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tlpWebsiteBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tlpWebsiteBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            tlpWebsiteBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel pnlWebRuleHead = new Panel();
            pnlWebRuleHead.Dock = DockStyle.Fill;
            pnlWebRuleHead.Margin = new Padding(0, 0, 8, 0);
            Label lblWebConfTitle = new Label();
            lblWebConfTitle.Text = "已確認的候選白名單規則（僅分析入口 index.html）";
            lblWebConfTitle.AutoSize = true;
            lblWebConfTitle.Font = new Font("Microsoft JhengHei UI", 10.25F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblWebConfTitle.Location = new Point(0, 4);
            this.btnRemoveWebsiteRule = MakeSecondaryButton("移除選取", 90, 28);
            this.btnRemoveWebsiteRule.Dock = DockStyle.Right;
            pnlWebRuleHead.Controls.Add(lblWebConfTitle);
            pnlWebRuleHead.Controls.Add(this.btnRemoveWebsiteRule);

            Label lblWebWarnTitle = new Label();
            lblWebWarnTitle.Text = "入口 index.html 外部／相對資源提示";
            lblWebWarnTitle.Dock = DockStyle.Fill;
            lblWebWarnTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblWebWarnTitle.Font = new Font("Microsoft JhengHei UI", 10.25F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblWebWarnTitle.Margin = new Padding(8, 0, 0, 0);

            this.lstWebsiteConfirmedRules = new ListBox();
            this.lstWebsiteConfirmedRules.Dock = DockStyle.Fill;
            this.lstWebsiteConfirmedRules.Margin = new Padding(0, 4, 8, 0);
            this.lstWebsiteConfirmedRules.Font = new Font("Consolas", 10.5F);
            this.lstWebsiteConfirmedRules.IntegralHeight = false;

            this.txtWebsiteWarnings = new TextBox();
            this.txtWebsiteWarnings.Dock = DockStyle.Fill;
            this.txtWebsiteWarnings.Margin = new Padding(8, 4, 0, 0);
            this.txtWebsiteWarnings.Multiline = true;
            this.txtWebsiteWarnings.ReadOnly = true;
            this.txtWebsiteWarnings.ScrollBars = ScrollBars.Vertical;
            this.txtWebsiteWarnings.BackColor = ColSubtleBg;
            this.txtWebsiteWarnings.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);
            this.txtWebsiteWarnings.Text = "匯入時僅分析入口 index.html 之靜態外部連結；其他子頁、動態連結、轉址或外部資源請於「白名單管理」手動補充或匯入 TXT。";

            tlpWebsiteBody.Controls.Add(pnlWebRuleHead, 0, 0);
            tlpWebsiteBody.Controls.Add(lblWebWarnTitle, 1, 0);
            tlpWebsiteBody.Controls.Add(this.lstWebsiteConfirmedRules, 0, 1);
            tlpWebsiteBody.Controls.Add(this.txtWebsiteWarnings, 1, 1);

            cardWebsite.Controls.Add(tlpWebsiteBody);
            cardWebsite.Controls.Add(this.pnlWebsiteStatusBanner);
            cardWebsite.Controls.Add(this.lblWebsiteEntryPath);
            cardWebsite.Controls.Add(flpWebsiteBtns);
            cardWebsite.Controls.Add(lblWebsiteTitle);

            Panel spWeb = new Panel();
            spWeb.Dock = DockStyle.Top;
            spWeb.Height = 12;

            Panel cardWebsiteTips = new Panel();
            cardWebsiteTips.Dock = DockStyle.Top;
            cardWebsiteTips.AutoSize = true;
            cardWebsiteTips.BackColor = ColSubtleBg;
            cardWebsiteTips.Padding = new Padding(16, 12, 16, 12);
            AddBoxBorder(cardWebsiteTips, ColBorder);

            Label lblWebTipsTitle = new Label();
            lblWebTipsTitle.Text = "本地網站使用與安全須知";
            lblWebTipsTitle.Dock = DockStyle.Top;
            lblWebTipsTitle.Height = 26;
            lblWebTipsTitle.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136);

            Label lblWebTipsBody = new Label();
            lblWebTipsBody.Dock = DockStyle.Top;
            lblWebTipsBody.AutoSize = true;
            lblWebTipsBody.ForeColor = ColSecondary;
            lblWebTipsBody.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblWebTipsBody.Padding = new Padding(0, 4, 0, 0);
            lblWebTipsBody.Text =
                "• 入口固定為網站根目錄的 index.html；ZIP 支援直接位於根目錄，或僅有一層外包資料夾且其內含 index.html。\r\n" +
                "• 網站內子頁、圖片、CSS、JS、PDF 與 MP4 請使用相對路徑連結（例如 pages/intro.html、documents/guide.pdf），無須逐頁加入白名單。\r\n" +
                "• 切換模式或重新匯入為完整置換整套 website 目錄，舊內容（含手動新增檔案）都會清除，請先自行備份；僅修改已匯入網站時直接開啟資料夾編輯即可。\r\n" +
                "• 匯入時僅分析入口 index.html 的可辨識靜態外部 HTTP/HTTPS 連結，不掃描其他子頁或動態 JavaScript；其他子頁、轉址或外部資源請於「白名單管理」手動補充或匯入 whitelist.txt（請將 whitelist.txt 置於網站資料夾／ZIP 之外獨立管理）。網站目錄內檔案會全面開放瀏覽，請勿放入帳密或私密資料。";

            cardWebsiteTips.Controls.Add(lblWebTipsBody);
            cardWebsiteTips.Controls.Add(lblWebTipsTitle);

            this.pnlWebsiteSection.Controls.Add(cardWebsiteTips);
            this.pnlWebsiteSection.Controls.Add(spWeb);
            this.pnlWebsiteSection.Controls.Add(cardWebsite);

            pnlModeBody.Controls.Add(this.pnlTemplateSection);
            pnlModeBody.Controls.Add(this.pnlCustomSection);
            pnlModeBody.Controls.Add(this.pnlWebsiteSection);
            stack.Controls.Add(pnlModeBody, 0, 3);

            // Row 4: Shared AI Prompt card (visible for both Custom HTML and Complete Local Website modes)
            this.cardSharedAiPrompt = CreateCardPanel(new Padding(16, 12, 16, 14));
            this.cardSharedAiPrompt.Margin = new Padding(0, 12, 0, 0);
            this.cardSharedAiPrompt.Visible = false;

            Label lblAiTitle = new Label();
            lblAiTitle.Text = "AI 首頁生成提示稿（適用於自訂網頁 HTML 與完整本地網站）";
            lblAiTitle.Dock = DockStyle.Top;
            lblAiTitle.Height = 28;
            lblAiTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            FlowLayoutPanel flpAiBtns = new FlowLayoutPanel();
            flpAiBtns.Dock = DockStyle.Top;
            flpAiBtns.Height = 44;
            flpAiBtns.Padding = new Padding(0, 4, 0, 0);

            this.btnCopyAiPrompt = MakeSecondaryButton("複製 AI 提示稿", 142, 36);
            this.btnCopyAiPrompt.Margin = new Padding(0, 0, 10, 0);
            this.btnExportAiPrompt = MakeSecondaryButton("匯出提示稿 (.txt)", 156, 36);
            this.btnExportAiPrompt.Margin = new Padding(0, 0, 10, 0);
            this.btnViewAiPrompt = MakeSecondaryButton("檢視提示稿內容", 142, 36);
            this.btnViewAiPrompt.ForeColor = ColPrimary;
            this.btnViewAiPrompt.Margin = new Padding(0);

            flpAiBtns.Controls.Add(this.btnCopyAiPrompt);
            flpAiBtns.Controls.Add(this.btnExportAiPrompt);
            flpAiBtns.Controls.Add(this.btnViewAiPrompt);

            this.cardSharedAiPrompt.Controls.Add(flpAiBtns);
            this.cardSharedAiPrompt.Controls.Add(lblAiTitle);
            stack.Controls.Add(this.cardSharedAiPrompt, 0, 4);

            this.pageHomepage.Controls.Add(stack);
        }

        // =====================================================================
        // Page 3: Whitelist Management (Top-to-Bottom: Collapsible Derived -> Manual -> Final)
        // =====================================================================
        private void BuildWhitelistPage()
        {
            this.pageWhitelist = CreatePageContainer();
            this.pageWhitelist.Visible = false;
            TableLayoutPanel stack = CreatePageStack(4);

            // Row 0: Title + On-demand examples button
            Panel pnlTop = new Panel();
            pnlTop.Dock = DockStyle.Fill;
            pnlTop.AutoSize = true;
            pnlTop.Margin = new Padding(0, 0, 0, 12);

            this.btnWhitelistHelp = MakeSecondaryButton("網址填寫範例", 136, 38);
            this.btnWhitelistHelp.Dock = DockStyle.Right;

            pnlTop.Controls.Add(CreatePageTitleBlock("白名單管理", "學生只能開啟清單內允許的網站，其餘網站將自動阻擋。"));
            pnlTop.Controls.Add(this.btnWhitelistHelp);
            stack.Controls.Add(pnlTop, 0, 0);

            // Row 1: Section 1 — Derived from homepage (COLLAPSED by default, click to expand, NO subtitle)
            this.pnlDerivedCard = new Panel();
            this.pnlDerivedCard.Dock = DockStyle.Fill;
            this.pnlDerivedCard.AutoSize = true;
            this.pnlDerivedCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            this.pnlDerivedCard.BackColor = ColSurface;
            this.pnlDerivedCard.Margin = new Padding(0, 0, 0, 12);
            AddBoxBorder(this.pnlDerivedCard, ColBorder);

            this.pnlDerivedHeader = new Panel();
            this.pnlDerivedHeader.Dock = DockStyle.Top;
            this.pnlDerivedHeader.Height = 46;
            this.pnlDerivedHeader.BackColor = ColSubtleBg;
            this.pnlDerivedHeader.Padding = new Padding(14, 10, 14, 10);
            this.pnlDerivedHeader.Cursor = Cursors.Hand;

            this.lblDerivedToggle = new Label();
            this.lblDerivedToggle.Text = "展開查看 ▾";
            this.lblDerivedToggle.Dock = DockStyle.Right;
            this.lblDerivedToggle.AutoSize = true;
            this.lblDerivedToggle.TextAlign = ContentAlignment.MiddleRight;
            this.lblDerivedToggle.ForeColor = ColPrimary;
            this.lblDerivedToggle.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lblDerivedToggle.Cursor = Cursors.Hand;

            FlowLayoutPanel flpDerLeft = new FlowLayoutPanel();
            flpDerLeft.Dock = DockStyle.Fill;
            flpDerLeft.WrapContents = false;
            flpDerLeft.Cursor = Cursors.Hand;

            this.lblDerivedHeaderTitle = new Label();
            this.lblDerivedHeaderTitle.Text = "1. 從首頁自動產生的候選規則";
            this.lblDerivedHeaderTitle.AutoSize = true;
            this.lblDerivedHeaderTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lblDerivedHeaderTitle.ForeColor = ColText;
            this.lblDerivedHeaderTitle.Margin = new Padding(0, 0, 10, 0);
            this.lblDerivedHeaderTitle.Cursor = Cursors.Hand;

            this.lblDerivedCountBadge = CreateCountPill("0 筆", ColPrimarySoft, ColPrimary);
            this.lblDerivedCountBadge.Margin = new Padding(0, 1, 0, 0);
            this.lblDerivedCountBadge.Cursor = Cursors.Hand;

            flpDerLeft.Controls.Add(this.lblDerivedHeaderTitle);
            flpDerLeft.Controls.Add(this.lblDerivedCountBadge);

            this.pnlDerivedHeader.Controls.Add(flpDerLeft);
            this.pnlDerivedHeader.Controls.Add(this.lblDerivedToggle);

            this.pnlDerivedBody = new Panel();
            this.pnlDerivedBody.Dock = DockStyle.Top;
            this.pnlDerivedBody.Height = 148;
            this.pnlDerivedBody.BackColor = ColSurface;
            this.pnlDerivedBody.Padding = new Padding(14, 10, 14, 12);
            this.pnlDerivedBody.Visible = false;
            AddTopBorder(this.pnlDerivedBody, ColBorder);

            this.lstDerivedRules = new ListBox();
            this.lstDerivedRules.Dock = DockStyle.Fill;
            this.lstDerivedRules.Font = new Font("Consolas", 10.5F);
            this.lstDerivedRules.BackColor = ColSubtleBg;
            this.lstDerivedRules.IntegralHeight = false;
            this.lstDerivedRules.HorizontalScrollbar = true;
            this.pnlDerivedBody.Controls.Add(this.lstDerivedRules);

            this.pnlDerivedCard.Controls.Add(this.pnlDerivedBody);
            this.pnlDerivedCard.Controls.Add(this.pnlDerivedHeader);
            stack.Controls.Add(this.pnlDerivedCard, 0, 1);

            // Row 2: Section 2 — Extra Manual Rules (Primary editing area with crisp border & brief hint)
            Panel cardManual = CreateCardPanel(new Padding(16, 12, 16, 14));
            cardManual.AutoSize = false;
            cardManual.Height = 236;
            cardManual.Margin = new Padding(0, 0, 0, 12);

            Panel pnlManHead = new Panel();
            pnlManHead.Dock = DockStyle.Top;
            pnlManHead.Height = 36;

            Label lblManTitle = new Label();
            lblManTitle.Text = "2. 額外允許的網站（手動補充／匯入 TXT）";
            lblManTitle.AutoSize = true;
            lblManTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblManTitle.Location = new Point(0, 4);

            FlowLayoutPanel flpManRight = new FlowLayoutPanel();
            flpManRight.Dock = DockStyle.Right;
            flpManRight.AutoSize = true;
            flpManRight.WrapContents = false;
            flpManRight.FlowDirection = FlowDirection.RightToLeft;

            this.lblManualCountBadge = CreateCountPill("1 筆", Color.FromArgb(238, 241, 246), ColSecondary);
            this.lblManualCountBadge.Margin = new Padding(8, 3, 0, 0);

            this.btnImportWhitelistTxt = MakeSecondaryButton("匯入 TXT...", 116, 30);
            this.btnImportWhitelistTxt.Margin = new Padding(0, 1, 0, 0);

            flpManRight.Controls.Add(this.lblManualCountBadge);
            flpManRight.Controls.Add(this.btnImportWhitelistTxt);

            pnlManHead.Controls.Add(lblManTitle);
            pnlManHead.Controls.Add(flpManRight);

            Label lblManHint = new Label();
            lblManHint.Text = "每行填寫一個明確的 http:// 或 https:// 規則；編輯或匯入 TXT 尚未套用至系統，刪除首頁按鈕或切換模式不會影響手動規則。";
            lblManHint.Dock = DockStyle.Top;
            lblManHint.Height = 26;
            lblManHint.AutoEllipsis = true;
            lblManHint.ForeColor = ColSecondary;
            lblManHint.Font = new Font("Microsoft JhengHei UI", 9.75F, FontStyle.Regular, GraphicsUnit.Point, 136);

            Panel pnlManualBoxWrap = new Panel();
            pnlManualBoxWrap.Dock = DockStyle.Fill;
            pnlManualBoxWrap.BackColor = ColSurface;
            pnlManualBoxWrap.Padding = new Padding(8, 6, 8, 6);
            AddBoxBorder(pnlManualBoxWrap, ColInputBorder);

            this.txtManualRules = new TextBox();
            this.txtManualRules.Dock = DockStyle.Fill;
            this.txtManualRules.BorderStyle = BorderStyle.None;
            this.txtManualRules.BackColor = ColSurface;
            this.txtManualRules.Multiline = true;
            this.txtManualRules.ScrollBars = ScrollBars.Both;
            this.txtManualRules.WordWrap = false;
            this.txtManualRules.Font = new Font("Consolas", 11F);
            WireFocusBorder(this.txtManualRules, pnlManualBoxWrap);
            pnlManualBoxWrap.Controls.Add(this.txtManualRules);

            cardManual.Controls.Add(pnlManualBoxWrap);
            cardManual.Controls.Add(lblManHint);
            cardManual.Controls.Add(pnlManHead);
            stack.Controls.Add(cardManual, 0, 2);

            // Row 3: Section 3 — Final Merged List (Read-only, includes required homepage URI, NO extra subtitle)
            Panel cardFinal = CreateCardPanel(new Padding(16, 12, 16, 14));
            cardFinal.AutoSize = false;
            cardFinal.Height = 236;

            Panel pnlFinalHead = new Panel();
            pnlFinalHead.Dock = DockStyle.Top;
            pnlFinalHead.Height = 34;

            Label lblFinalTitle = new Label();
            lblFinalTitle.Text = "3. 預計套用的白名單（唯讀，含必要本機規則與來源，尚未套用前不等於系統實況）";
            lblFinalTitle.AutoSize = true;
            lblFinalTitle.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblFinalTitle.Location = new Point(0, 3);

            this.lblFinalCountBadge = CreateCountPill("共 0 / 1000 筆", ColPrimarySoft, ColPrimary);
            this.lblFinalCountBadge.Dock = DockStyle.Right;
            this.lblFinalCountBadge.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);

            pnlFinalHead.Controls.Add(lblFinalTitle);
            pnlFinalHead.Controls.Add(this.lblFinalCountBadge);

            this.lstFinalRules = new ListBox();
            this.lstFinalRules.Dock = DockStyle.Fill;
            this.lstFinalRules.Font = new Font("Consolas", 10.5F);
            this.lstFinalRules.BackColor = ColSubtleBg;
            this.lstFinalRules.IntegralHeight = false;
            this.lstFinalRules.HorizontalScrollbar = true;

            cardFinal.Controls.Add(this.lstFinalRules);
            cardFinal.Controls.Add(pnlFinalHead);
            stack.Controls.Add(cardFinal, 0, 3);

            this.pageWhitelist.Controls.Add(stack);
        }

        // =====================================================================
        // Page 4: Browser & Display Settings (Compact, Larger Fonts, NO Uninstall)
        // =====================================================================
        private void BuildSettingsPage()
        {
            this.pageSettings = CreatePageContainer();
            this.pageSettings.Visible = false;
            TableLayoutPanel stack = CreatePageStack(3);

            // Row 0: Title
            Panel pnlTop = CreatePageTitleBlock("瀏覽器及畫面設定", "調整開機登入名稱、閒置自動重設、畫面比例與桌面捷徑。");
            pnlTop.Margin = new Padding(0, 0, 0, 12);
            stack.Controls.Add(pnlTop, 0, 0);

            // Row 1: Compact 2-column form card
            Panel cardForm = CreateCardPanel(new Padding(18, 14, 18, 14));
            cardForm.Margin = new Padding(0, 0, 0, 14);

            TableLayoutPanel tlpForm = new TableLayoutPanel();
            tlpForm.Dock = DockStyle.Top;
            tlpForm.AutoSize = true;
            tlpForm.ColumnCount = 2;
            tlpForm.RowCount = 4;
            tlpForm.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168F));
            tlpForm.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // 1. Display Name
            tlpForm.Controls.Add(CreateSettingRowLabel("開機登入名稱"), 0, 0);
            Panel pnlDn = new Panel();
            pnlDn.Dock = DockStyle.Fill;
            pnlDn.AutoSize = true;
            pnlDn.Padding = new Padding(0, 2, 0, 10);
            Panel wrapDn = CreateCrispTextBoxWrap(out this.txtDisplayName, 320);
            wrapDn.Location = new Point(0, 0);
            Label lblDnHint = new Label();
            lblDnHint.Text = "顯示在 Windows 登入畫面的名稱（預設 LibraryKiosk）。";
            lblDnHint.AutoSize = true;
            lblDnHint.ForeColor = ColSecondary;
            lblDnHint.Font = new Font("Microsoft JhengHei UI", 9.75F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblDnHint.Location = new Point(0, 38);
            pnlDn.Controls.Add(wrapDn);
            pnlDn.Controls.Add(lblDnHint);
            tlpForm.Controls.Add(pnlDn, 1, 0);

            // 2. Idle timeout
            tlpForm.Controls.Add(CreateSettingRowLabel("閒置自動重設"), 0, 1);
            Panel pnlIdle = new Panel();
            pnlIdle.Dock = DockStyle.Fill;
            pnlIdle.AutoSize = true;
            pnlIdle.Padding = new Padding(0, 10, 0, 10);
            AddTopBorder(pnlIdle, ColBorder);
            this.numIdleMinutes = new NumericUpDown();
            this.numIdleMinutes.Location = new Point(0, 12);
            this.numIdleMinutes.Size = new Size(106, 29);
            this.numIdleMinutes.Minimum = 0;
            this.numIdleMinutes.Maximum = 1440;
            this.numIdleMinutes.Value = 15;
            this.numIdleMinutes.Font = new Font("Microsoft JhengHei UI", 11F);
            Label lblMin = new Label();
            lblMin.Text = "分鐘（0 代表關閉，上限 1440）";
            lblMin.AutoSize = true;
            lblMin.ForeColor = ColSecondary;
            lblMin.Font = new Font("Microsoft JhengHei UI", 10F);
            lblMin.Location = new Point(116, 15);
            Label lblIdleHint = new Label();
            lblIdleHint.Text = "超過時間未操作會自動清除瀏覽紀錄並回到首頁。";
            lblIdleHint.AutoSize = true;
            lblIdleHint.ForeColor = ColSecondary;
            lblIdleHint.Font = new Font("Microsoft JhengHei UI", 9.75F);
            lblIdleHint.Location = new Point(0, 46);
            pnlIdle.Controls.Add(this.numIdleMinutes);
            pnlIdle.Controls.Add(lblMin);
            pnlIdle.Controls.Add(lblIdleHint);
            tlpForm.Controls.Add(pnlIdle, 1, 1);

            // 3. Edge display scale
            tlpForm.Controls.Add(CreateSettingRowLabel("瀏覽器顯示比例"), 0, 2);
            Panel pnlScale = new Panel();
            pnlScale.Dock = DockStyle.Fill;
            pnlScale.AutoSize = true;
            pnlScale.Padding = new Padding(0, 10, 0, 10);
            AddTopBorder(pnlScale, ColBorder);
            this.cboEdgeScale = new ComboBox();
            this.cboEdgeScale.DropDownStyle = ComboBoxStyle.DropDownList;
            this.cboEdgeScale.Location = new Point(0, 12);
            this.cboEdgeScale.Size = new Size(240, 30);
            this.cboEdgeScale.Font = new Font("Microsoft JhengHei UI", 11F);
            this.cboEdgeScale.Items.Add("跟隨系統（預設）");
            this.cboEdgeScale.Items.Add("100%");
            this.cboEdgeScale.Items.Add("125%");
            this.cboEdgeScale.Items.Add("150%");
            this.cboEdgeScale.SelectedIndex = 0;
            Label lblScaleHint = new Label();
            lblScaleHint.Text = "只調整專用瀏覽器縮放，不影響 Windows 系統或管理員桌面。";
            lblScaleHint.AutoSize = true;
            lblScaleHint.ForeColor = ColSecondary;
            lblScaleHint.Font = new Font("Microsoft JhengHei UI", 9.75F);
            lblScaleHint.Location = new Point(0, 48);
            pnlScale.Controls.Add(this.cboEdgeScale);
            pnlScale.Controls.Add(lblScaleHint);
            tlpForm.Controls.Add(pnlScale, 1, 2);

            // 4. Desktop shortcut
            tlpForm.Controls.Add(CreateSettingRowLabel("管理員桌面捷徑"), 0, 3);
            Panel pnlShortcut = new Panel();
            pnlShortcut.Dock = DockStyle.Fill;
            pnlShortcut.AutoSize = true;
            pnlShortcut.Padding = new Padding(0, 10, 0, 2);
            AddTopBorder(pnlShortcut, ColBorder);
            this.chkDesktopShortcut = new CheckBox();
            this.chkDesktopShortcut.Text = "套用完成時，在管理員桌面建立「首頁資料夾」捷徑";
            this.chkDesktopShortcut.AutoSize = true;
            this.chkDesktopShortcut.Font = new Font("Microsoft JhengHei UI", 11F);
            this.chkDesktopShortcut.Location = new Point(0, 12);
            this.chkDesktopShortcut.Checked = false;
            this.lblDesktopPathInfo = new Label();
            this.lblDesktopPathInfo.Text = "桌面位置：-";
            this.lblDesktopPathInfo.AutoSize = true;
            this.lblDesktopPathInfo.ForeColor = ColMuted;
            this.lblDesktopPathInfo.Font = new Font("Microsoft JhengHei UI", 9.5F);
            this.lblDesktopPathInfo.Location = new Point(22, 42);
            pnlShortcut.Controls.Add(this.chkDesktopShortcut);
            pnlShortcut.Controls.Add(this.lblDesktopPathInfo);
            tlpForm.Controls.Add(pnlShortcut, 1, 3);

            cardForm.Controls.Add(tlpForm);
            stack.Controls.Add(cardForm, 0, 1);

            // Row 2: Concise Built-in Protection Card
            Panel cardSecurity = new Panel();
            cardSecurity.Dock = DockStyle.Fill;
            cardSecurity.AutoSize = true;
            cardSecurity.BackColor = ColSubtleBg;
            cardSecurity.Padding = new Padding(16, 12, 16, 12);
            AddBoxBorder(cardSecurity, ColBorder);

            Panel pnlSecHead = new Panel();
            pnlSecHead.Dock = DockStyle.Top;
            pnlSecHead.Height = 28;
            Label lblSecTitle = new Label();
            lblSecTitle.Text = "內建安全保護（系統自動啟用）";
            lblSecTitle.AutoSize = true;
            lblSecTitle.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136);
            this.lnkSettingsDiagnostics = new LinkLabel();
            this.lnkSettingsDiagnostics.Text = "檢視系統診斷與技術參數";
            this.lnkSettingsDiagnostics.AutoSize = true;
            this.lnkSettingsDiagnostics.Dock = DockStyle.Right;
            this.lnkSettingsDiagnostics.LinkColor = ColPrimary;
            this.lnkSettingsDiagnostics.LinkBehavior = LinkBehavior.HoverUnderline;
            this.lnkSettingsDiagnostics.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);
            pnlSecHead.Controls.Add(lblSecTitle);
            pnlSecHead.Controls.Add(this.lnkSettingsDiagnostics);

            Label lblSecBullets = new Label();
            lblSecBullets.Dock = DockStyle.Top;
            lblSecBullets.AutoSize = true;
            lblSecBullets.ForeColor = ColSecondary;
            lblSecBullets.Font = new Font("Microsoft JhengHei UI", 10.25F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblSecBullets.Padding = new Padding(0, 4, 0, 0);
            lblSecBullets.Text =
                "• 公開瀏覽模式：離開或閒置重設時自動清除瀏覽紀錄，網址列固定唯讀。\r\n" +
                "• 返回管理員：隨時可按 Ctrl + Alt + Del 切換回原本的管理員帳號。";

            cardSecurity.Controls.Add(lblSecBullets);
            cardSecurity.Controls.Add(pnlSecHead);
            stack.Controls.Add(cardSecurity, 0, 2);

            this.pageSettings.Controls.Add(stack);
        }

        // =====================================================================
        // Helper Factories (Pure WinForms Native Controls)
        // =====================================================================
        private static Panel CreatePageContainer()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.AutoSize = true;
            p.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.BackColor = ColAppBg;
            return p;
        }

        private static TableLayoutPanel CreatePageStack(int rowCount)
        {
            TableLayoutPanel tlp = new TableLayoutPanel();
            tlp.Dock = DockStyle.Top;
            tlp.AutoSize = true;
            tlp.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tlp.ColumnCount = 1;
            tlp.RowCount = rowCount;
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < rowCount; i++)
            {
                tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }
            return tlp;
        }

        private static Panel CreatePageTitleBlock(string title, string subtitle)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.AutoSize = true;

            Label lblT = new Label();
            lblT.Text = title;
            lblT.AutoSize = true;
            lblT.Font = new Font("Microsoft JhengHei UI", 15.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblT.ForeColor = ColText;
            lblT.Dock = DockStyle.Top;

            Label lblS = new Label();
            lblS.Text = subtitle;
            lblS.AutoSize = true;
            lblS.Font = new Font("Microsoft JhengHei UI", 10.25F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblS.ForeColor = ColSecondary;
            lblS.Dock = DockStyle.Top;
            lblS.Padding = new Padding(0, 2, 0, 0);

            p.Controls.Add(lblS);
            p.Controls.Add(lblT);
            return p;
        }

        private static Panel CreateCardPanel(Padding padding)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.AutoSize = true;
            p.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.BackColor = ColSurface;
            p.Padding = padding;
            AddBoxBorder(p, ColBorder);
            return p;
        }

        private static Panel CreateEnvMiniCard(string title, out Label descLabel, Padding margin)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = ColSubtleBg;
            card.Padding = new Padding(12, 8, 12, 8);
            card.Margin = margin;
            AddBoxBorder(card, ColBorder);

            Label lblT = new Label();
            lblT.Text = title;
            lblT.Dock = DockStyle.Top;
            lblT.Height = 22;
            lblT.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblT.ForeColor = ColText;

            descLabel = new Label();
            descLabel.Text = "-";
            descLabel.Dock = DockStyle.Fill;
            descLabel.AutoEllipsis = true;
            descLabel.Font = new Font("Microsoft JhengHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            descLabel.ForeColor = ColSecondary;

            card.Controls.Add(descLabel);
            card.Controls.Add(lblT);
            return card;
        }

        private static Panel CreateMetricTile(string caption, out Label valueLabel, Padding margin)
        {
            Panel tile = new Panel();
            tile.Dock = DockStyle.Fill;
            tile.BackColor = ColSubtleBg;
            tile.Padding = new Padding(12, 8, 12, 8);
            tile.Margin = margin;
            AddBoxBorder(tile, ColBorder);

            Label lblCap = new Label();
            lblCap.Text = caption;
            lblCap.Dock = DockStyle.Top;
            lblCap.Height = 20;
            lblCap.Font = new Font("Microsoft JhengHei UI", 9.25F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblCap.ForeColor = ColMuted;

            valueLabel = new Label();
            valueLabel.Text = "-";
            valueLabel.Dock = DockStyle.Fill;
            valueLabel.AutoEllipsis = true;
            valueLabel.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            valueLabel.ForeColor = ColText;

            tile.Controls.Add(valueLabel);
            tile.Controls.Add(lblCap);
            return tile;
        }

        private static Panel CreateQuickCard(string title, string hint, out Label summaryLabel, Padding margin)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = ColSurface;
            card.Padding = new Padding(14, 12, 14, 10);
            card.Margin = margin;
            card.Cursor = Cursors.Hand;
            AddBoxBorder(card, ColBorder);

            Panel head = new Panel();
            head.Dock = DockStyle.Top;
            head.Height = 26;
            head.Cursor = Cursors.Hand;

            Label lblT = new Label();
            lblT.Text = title;
            lblT.AutoSize = true;
            lblT.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lblT.ForeColor = ColText;
            lblT.Cursor = Cursors.Hand;

            Label lblArrow = new Label();
            lblArrow.Text = "→";
            lblArrow.Dock = DockStyle.Right;
            lblArrow.AutoSize = true;
            lblArrow.ForeColor = ColPrimary;
            lblArrow.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            lblArrow.Cursor = Cursors.Hand;

            head.Controls.Add(lblT);
            head.Controls.Add(lblArrow);

            summaryLabel = new Label();
            summaryLabel.Text = "-";
            summaryLabel.Dock = DockStyle.Top;
            summaryLabel.Height = 26;
            summaryLabel.AutoEllipsis = true;
            summaryLabel.ForeColor = ColPrimary;
            summaryLabel.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);
            summaryLabel.Cursor = Cursors.Hand;

            Label lblHint = new Label();
            lblHint.Text = hint;
            lblHint.Dock = DockStyle.Fill;
            lblHint.ForeColor = ColMuted;
            lblHint.Font = new Font("Microsoft JhengHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point, 136);
            lblHint.Cursor = Cursors.Hand;

            card.Controls.Add(lblHint);
            card.Controls.Add(summaryLabel);
            card.Controls.Add(head);
            return card;
        }

        private static Panel CreateCompactModeCard(string title, bool isChecked, out RadioButton radio, Padding margin)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.Height = 46;
            card.BackColor = isChecked ? ColPrimarySoft : ColSurface;
            card.Padding = new Padding(14, 4, 12, 4);
            card.Margin = margin;
            card.Cursor = Cursors.Hand;
            AddBoxBorder(card, isChecked ? ColPrimary : ColBorder);

            radio = new RadioButton();
            radio.Text = title;
            radio.Checked = isChecked;
            radio.AutoSize = false;
            radio.Dock = DockStyle.Fill;
            radio.TextAlign = ContentAlignment.MiddleLeft;
            radio.CheckAlign = ContentAlignment.MiddleLeft;
            radio.Font = new Font("Microsoft JhengHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            radio.ForeColor = ColText;
            radio.Cursor = Cursors.Hand;

            card.Controls.Add(radio);
            return card;
        }

        private static Panel CreateCrispLabeledInput(string labelText, out TextBox textBox, Padding margin)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.Height = 60;
            p.Margin = margin;

            Label lbl = new Label();
            lbl.Text = labelText;
            lbl.Dock = DockStyle.Top;
            lbl.Height = 24;
            lbl.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lbl.ForeColor = ColText;

            Panel wrap = CreateCrispTextBoxWrap(out textBox, 0);
            wrap.Dock = DockStyle.Top;

            p.Controls.Add(wrap);
            p.Controls.Add(lbl);
            return p;
        }

        private static Panel CreateCrispTextBoxWrap(out TextBox textBox, int fixedWidth)
        {
            Panel wrap = new Panel();
            wrap.Height = 34;
            if (fixedWidth > 0) wrap.Width = fixedWidth;
            wrap.BackColor = ColSurface;
            wrap.Padding = new Padding(8, 6, 8, 5);
            AddBoxBorder(wrap, ColInputBorder);

            textBox = new TextBox();
            textBox.Dock = DockStyle.Fill;
            textBox.BorderStyle = BorderStyle.None;
            textBox.BackColor = ColSurface;
            textBox.ForeColor = ColText;
            textBox.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
            WireFocusBorder(textBox, wrap);

            wrap.Controls.Add(textBox);
            return wrap;
        }

        private static void WireFocusBorder(Control input, Panel wrapper)
        {
            input.Enter += delegate { SetBoxBorderColor(wrapper, ColPrimary); };
            input.Leave += delegate { SetBoxBorderColor(wrapper, ColInputBorder); };
        }

        private static Panel CreateAssetPickerCard(
            string title,
            out Label infoLabel,
            out Button pickButton,
            out Button clearButton,
            Padding margin)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.Height = 72;
            p.BackColor = ColSubtleBg;
            p.Padding = new Padding(12, 8, 12, 8);
            p.Margin = margin;
            AddBoxBorder(p, ColBorder);

            Label lblT = new Label();
            lblT.Text = title;
            lblT.Dock = DockStyle.Top;
            lblT.Height = 22;
            lblT.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);

            Panel row = new Panel();
            row.Dock = DockStyle.Fill;

            clearButton = MakeSecondaryButton("清除", 60, 32);
            clearButton.Dock = DockStyle.Right;
            clearButton.ForeColor = ColSecondary;

            Panel gap = new Panel();
            gap.Dock = DockStyle.Right;
            gap.Width = 6;

            pickButton = MakeSecondaryButton("選擇圖片...", 104, 32);
            pickButton.Dock = DockStyle.Right;

            infoLabel = new Label();
            infoLabel.Text = "未設定";
            infoLabel.Dock = DockStyle.Fill;
            infoLabel.TextAlign = ContentAlignment.MiddleLeft;
            infoLabel.AutoEllipsis = true;
            infoLabel.ForeColor = ColSecondary;
            infoLabel.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);

            row.Controls.Add(infoLabel);
            row.Controls.Add(pickButton);
            row.Controls.Add(gap);
            row.Controls.Add(clearButton);

            p.Controls.Add(row);
            p.Controls.Add(lblT);
            return p;
        }

        private static Label CreateSettingRowLabel(string text)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Dock = DockStyle.Fill;
            lbl.Padding = new Padding(0, 12, 8, 0);
            lbl.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lbl.ForeColor = ColText;
            return lbl;
        }

        private static Label CreateCountPill(string text, Color bg, Color fg)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.AutoSize = true;
            lbl.Padding = new Padding(10, 3, 10, 3);
            lbl.BackColor = bg;
            lbl.ForeColor = fg;
            lbl.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point, 136);
            lbl.TextAlign = ContentAlignment.MiddleCenter;
            return lbl;
        }

        private static Button MakeNavButton(string text, int topY)
        {
            Button btn = new Button();
            btn.Text = "   " + text;
            btn.TextAlign = ContentAlignment.MiddleLeft;
            btn.Location = new Point(10, topY);
            btn.Size = new Size(214, 44);
            btn.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = ColAppBg;
            btn.BackColor = ColSurface;
            btn.ForeColor = ColText;
            btn.Font = new Font("Microsoft JhengHei UI", 11F, FontStyle.Regular, GraphicsUnit.Point, 136);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private static Button MakeSideUtilityButton(string text)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.TextAlign = ContentAlignment.MiddleLeft;
            btn.Height = 34;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = ColAppBg;
            btn.BackColor = ColSubtleBg;
            btn.ForeColor = ColSecondary;
            btn.Font = new Font("Microsoft JhengHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point, 136);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private static Button MakePrimaryButton(string text, int width, int height)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Size = new Size(width, height);
            btn.BackColor = ColPrimary;
            btn.ForeColor = Color.White;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.Font = new Font("Microsoft JhengHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point, 136);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private static Button MakeSecondaryButton(string text, int width, int height)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Size = new Size(width, height);
            btn.BackColor = ColSurface;
            btn.ForeColor = ColText;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = ColBorderStrong;
            btn.FlatAppearance.BorderSize = 1;
            btn.Font = new Font("Microsoft JhengHei UI", 10.25F, FontStyle.Regular, GraphicsUnit.Point, 136);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private static void AddBoxBorder(Control control, Color color)
        {
            control.Tag = color;
            control.Paint += delegate(object sender, PaintEventArgs e)
            {
                Control c = (Control)sender;
                Color borderCol = c.Tag is Color ? (Color)c.Tag : ColBorder;
                ControlPaint.DrawBorder(e.Graphics, c.ClientRectangle, borderCol, ButtonBorderStyle.Solid);
            };
        }

        private static void SetBoxBorderColor(Control control, Color color)
        {
            control.Tag = color;
            control.Invalidate();
        }

        private static void AddTopBorder(Control control, Color color)
        {
            control.Paint += delegate(object sender, PaintEventArgs e)
            {
                Control c = (Control)sender;
                using (Pen p = new Pen(color))
                {
                    e.Graphics.DrawLine(p, 0, 0, c.Width, 0);
                }
            };
        }

        private static void AddBottomBorder(Control control, Color color)
        {
            control.Paint += delegate(object sender, PaintEventArgs e)
            {
                Control c = (Control)sender;
                using (Pen p = new Pen(color))
                {
                    e.Graphics.DrawLine(p, 0, c.Height - 1, c.Width, c.Height - 1);
                }
            };
        }

        private static void AddRightBorder(Control control, Color color)
        {
            control.Paint += delegate(object sender, PaintEventArgs e)
            {
                Control c = (Control)sender;
                using (Pen p = new Pen(color))
                {
                    e.Graphics.DrawLine(p, c.Width - 1, 0, c.Width - 1, c.Height);
                }
            };
        }
    }
}

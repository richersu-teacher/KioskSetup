using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace KioskSetup
{
    public enum PreflightUrlBlocklistDecision
    {
        Continue,
        DeleteEmptyAndContinue,
        Cancel
    }

    public sealed class KioskApplyOptions
    {
        public string KioskDirectory { get; set; }
        public KioskSettings Settings { get; set; }
        public List<string> FinalAllowlist { get; set; }
        public bool OverwriteHomepage { get; set; }
        public bool PreserveExistingHomepage { get; set; }
        public bool ReplaceWholeWebsite { get; set; }
        public WebsiteImportValidation PendingWebsiteSource { get; set; }
        public string PendingCustomHtmlPath { get; set; }
        public Func<MachineUrlBlocklistCheckResult, PreflightUrlBlocklistDecision> UrlBlocklistPrompt { get; set; }
        public Action<string> Log { get; set; }
        public Action<string> WriteHomepageAction { get; set; }
    }

    public sealed class KioskApplyResult
    {
        public bool Ok { get; set; }
        public bool Cancelled { get; set; }
        public string FailedStage { get; set; }
        public string Error { get; set; }
        public string KioskSid { get; set; }
        public string KioskAccount { get; set; }
        public string AppliedStartUri { get; set; }
        public string AppliedRequiredAllowlistRule { get; set; }
        public bool DeletedEmptyMachineUrlBlocklist { get; set; }
        public bool ShortcutCreated { get; set; }
        public string ShortcutPath { get; set; }
        public string ShortcutError { get; set; }
        public bool HomepagePrepared { get; set; }
        public bool AssignedAccessApplied { get; set; }
        public bool GpoWriteSucceeded { get; set; }
        public bool GpoReadBackVerified { get; set; }
        public bool GpUpdateSucceeded { get; set; }
        public bool SettingsSaved { get; set; }
        public KioskAccessResult AccessResult { get; set; }
        public EdgePolicySnapshot PolicySnapshot { get; set; }
        public GpUpdateResult GpUpdate { get; set; }
    }

    public sealed class HomepageSaveResult
    {
        public bool Ok { get; set; }
        public bool HomepageUpdated { get; set; }
        public bool SettingsSaved { get; set; }
        public string AppliedMode { get; set; }
        public string RequiredAllowlistRule { get; set; }
        public string FailedStage { get; set; }
        public string Error { get; set; }
    }

    public sealed class KioskFullClearResult
    {
        public bool Ok { get; set; }
        public string TargetDirectory { get; set; }
        public string FailedStage { get; set; }
        public string Error { get; set; }
    }

    public sealed class KioskRemoveOptions
    {
        public string KioskDirectory { get; set; }
        public string ExpectedSidOverride { get; set; }
        public bool KeepData { get; set; }
        public Action<string> Log { get; set; }
    }

    public sealed class KioskRemoveResult
    {
        public bool Ok { get; set; }
        public bool NothingToRemove { get; set; }
        public bool NativeRemoveSucceeded { get; set; }
        public bool DataCleanupFailed { get; set; }
        public string DataCleanupError { get; set; }
        public string FailedStage { get; set; }
        public string Error { get; set; }
        public string KioskSid { get; set; }
        public List<string> DeletedFiles { get; set; }
        public bool DeletedWebsiteDirectory { get; set; }
        public bool DeletedEmptyDirectory { get; set; }
        public bool DeletedShortcut { get; set; }
        public string ShortcutNote { get; set; }
        public KioskAccessResult AccessResult { get; set; }
        public EdgePolicyRemoveResult PolicyRemoveResult { get; set; }
        public GpUpdateResult GpUpdate { get; set; }

        public KioskRemoveResult()
        {
            DeletedFiles = new List<string>();
        }
    }

    public sealed class KioskUpdateWhitelistResult
    {
        public bool Ok { get; set; }
        public string FailedStage { get; set; }
        public string Error { get; set; }
        public string KioskSid { get; set; }
        public string KioskAccount { get; set; }
        public bool GpoWriteSucceeded { get; set; }
        public bool GpoReadBackVerified { get; set; }
        public bool GpUpdateSucceeded { get; set; }
        public bool SettingsSaved { get; set; }
        public EdgePolicySnapshot PolicySnapshot { get; set; }
        public GpUpdateResult GpUpdate { get; set; }
    }

    /// <summary>
    /// Shared orchestration workflows invoked by both WinForms UI (MainForm) and CLI (Program).
    /// Reuses KioskAccess and KioskEdgePolicy directly without duplicating core native logic.
    /// </summary>
    public static class KioskWorkflow
    {
        public const string ShortcutFileName = "Kiosk 首頁資料夾.lnk";
        public const string ShortcutDescription = "KioskSetup 建立的 Kiosk 資料夾捷徑";

        private static readonly Guid FolderIdDesktop = new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(
            [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
            uint dwFlags,
            IntPtr hToken,
            out IntPtr ppszPath);

        public static string GetAdminDesktopPath()
        {
            IntPtr pPath = IntPtr.Zero;
            try
            {
                int hr = SHGetKnownFolderPath(FolderIdDesktop, 0, IntPtr.Zero, out pPath);
                if (hr == 0 && pPath != IntPtr.Zero)
                {
                    string path = Marshal.PtrToStringUni(pPath);
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        return path;
                    }
                }
            }
            catch
            {
                // Fallback below.
            }
            finally
            {
                if (pPath != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(pPath);
                }
            }

            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        public static string GetShortcutPath(string desktopDirectory)
        {
            return Path.Combine(Path.GetFullPath(desktopDirectory), ShortcutFileName);
        }

        public static string CreateLibraryFolderShortcut(string desktopDirectory, string kioskDirectory)
        {
            if (string.IsNullOrWhiteSpace(desktopDirectory))
            {
                throw new ArgumentException("Desktop directory is required.", "desktopDirectory");
            }
            if (string.IsNullOrWhiteSpace(kioskDirectory))
            {
                throw new ArgumentException("Kiosk directory is required.", "kioskDirectory");
            }

            Directory.CreateDirectory(desktopDirectory);
            string fullTarget = NormalizeDirectoryPath(kioskDirectory);
            string shortcutPath = GetShortcutPath(desktopDirectory);

            Type shellType = Type.GetTypeFromProgID("WScript.Shell", true);
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath });

                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { fullTarget });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { fullTarget });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { ShortcutDescription });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                return shortcutPath;
            }
            finally
            {
                ReleaseComSafe(shortcut);
                ReleaseComSafe(shell);
            }
        }

        public static bool RemoveLibraryFolderShortcutIfMatches(
            string desktopDirectory,
            string kioskDirectory,
            out string note)
        {
            note = null;
            if (string.IsNullOrWhiteSpace(desktopDirectory) || string.IsNullOrWhiteSpace(kioskDirectory))
            {
                note = "桌面或目標目錄路徑為空，未刪除捷徑。";
                return false;
            }

            string shortcutPath = GetShortcutPath(desktopDirectory);
            if (!File.Exists(shortcutPath))
            {
                note = "未找到工具建立的桌面捷徑。";
                return false;
            }

            string expectedTarget = NormalizeDirectoryPath(kioskDirectory);
            string actualTarget = null;
            string actualDesc = null;

            Type shellType = Type.GetTypeFromProgID("WScript.Shell", true);
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath });

                Type scType = shortcut.GetType();
                actualTarget = Convert.ToString(scType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null));
                actualDesc = Convert.ToString(scType.InvokeMember("Description", BindingFlags.GetProperty, null, shortcut, null));
            }
            finally
            {
                ReleaseComSafe(shortcut);
                ReleaseComSafe(shell);
            }

            string normalizedActualTarget = string.IsNullOrWhiteSpace(actualTarget)
                ? string.Empty
                : NormalizeDirectoryPath(actualTarget);

            if (!string.Equals(actualDesc, ShortcutDescription, StringComparison.Ordinal))
            {
                note = "桌面捷徑非本工具建立（描述不符），已保留未刪除。";
                return false;
            }
            if (!string.Equals(normalizedActualTarget, expectedTarget, StringComparison.OrdinalIgnoreCase))
            {
                note = "桌面捷徑目標與目前 Kiosk 目錄不符，已保留未刪除。";
                return false;
            }

            LauncherManager.EnsurePathIsNotReparsePoint(shortcutPath, "桌面捷徑檔案");
            File.Delete(shortcutPath);
            note = "已移除桌面捷徑：" + shortcutPath;
            return true;
        }

        public static KioskApplyResult ApplyKiosk(KioskApplyOptions options)
        {
            KioskApplyResult result = new KioskApplyResult();
            Action<string> log = options.Log ?? delegate { };

            if (options == null || options.Settings == null)
            {
                result.FailedStage = "參數檢查";
                result.Error = "設定內容不可為空。";
                return result;
            }

            if (!KioskAccess.IsAdministrator())
            {
                result.FailedStage = "權限檢查";
                result.Error = "必須以系統管理員身分執行才能套用 Kiosk 設定。";
                return result;
            }

            string dir = string.IsNullOrWhiteSpace(options.KioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(options.KioskDirectory);
            string edgePath = KioskAccess.FindEdgeExecutablePath();
            if (string.IsNullOrEmpty(edgePath))
            {
                result.FailedStage = "環境檢查";
                result.Error = "找不到 Microsoft Edge 執行檔 (msedge.exe)。";
                return result;
            }

            // Step 1: One-shot preflight check on HKLM URLBlocklist (prompt only; defer actual deletion until AA query & validations pass).
            log("[步驟 1/7] 檢查整機 Edge URLBlocklist 政策機碼...");
            MachineUrlBlocklistCheckResult preflight;
            try
            {
                preflight = KioskEdgePolicy.CheckMachineUrlBlocklist();
            }
            catch (Exception ex)
            {
                result.FailedStage = "整機政策預檢";
                result.Error = "檢查 HKLM\\SOFTWARE\\Policies\\Microsoft\\Edge\\URLBlocklist 失敗：" + ex.Message;
                return result;
            }

            bool shouldDeleteEmptyMachineUrlBlocklist = false;
            if (preflight.State != MachineUrlBlocklistState.NotExists)
            {
                PreflightUrlBlocklistDecision decision = PreflightUrlBlocklistDecision.Cancel;
                if (options.UrlBlocklistPrompt != null)
                {
                    decision = options.UrlBlocklistPrompt(preflight);
                }

                if (decision == PreflightUrlBlocklistDecision.Cancel)
                {
                    result.Cancelled = true;
                    result.FailedStage = "整機政策預檢";
                    result.Error = "教師已取消本次套用。";
                    log("  已取消本次套用，未修改任何系統設定。");
                    return result;
                }

                if (preflight.State == MachineUrlBlocklistState.Empty &&
                    decision == PreflightUrlBlocklistDecision.DeleteEmptyAndContinue)
                {
                    shouldDeleteEmptyMachineUrlBlocklist = true;
                    log("  教師已確認移除整機空白 URLBlocklist 機碼（將於前置核對通過後執行）。");
                }
                else if (preflight.State == MachineUrlBlocklistState.HasRules)
                {
                    log("  偵測到整機 URLBlocklist 含實際規則，未修改，依教師確認繼續套用。");
                }
            }
            else
            {
                log("  整機 URLBlocklist 機碼不存在，正常繼續。");
            }

            // Step 2: Query live Assigned Access state.
            log("[步驟 2/7] 查詢目前 Windows Assigned Access 狀態...");
            KioskAccessResult existing = KioskAccess.Query();
            result.AccessResult = existing;
            if (!existing.Ok)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = existing.Error ?? "查詢 Assigned Access 失敗。";
                return result;
            }
            if (!existing.CleanupSucceeded)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = "查詢後暫存工作清除失敗：" + (existing.CleanupError ?? "未知錯誤");
                return result;
            }
            if (existing.State == AssignedAccessState.ExternalKiosk)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = "偵測到外部或舊式 Kiosk 設定。本工具不會自動覆蓋或接管，請先依原流程解除後再試。";
                return result;
            }

            // Step 3: Validate homepage mode, disk state eligibility, and allowlist before modifying files or OS state.
            string homepageMode;
            if (!KioskSettings.TryParseHomepageMode(options.Settings.HomepageMode, out homepageMode))
            {
                result.FailedStage = "參數檢查";
                result.Error = "首頁模式無效：" + (options.Settings.HomepageMode ?? "<null>");
                return result;
            }
            options.Settings.HomepageMode = homepageMode;
            options.Settings.Normalize();

            KioskSettingsLoadResult diskLoad = KioskSettings.LoadWithStatus(KioskSettings.GetSettingsPath(dir));
            bool rootIsEmpty;
            bool rootHasAnyContent;
            string rootInspectErr;
            LauncherManager.InspectKioskDirectoryContent(dir, out rootIsEmpty, out rootHasAnyContent, out rootInspectErr);
            if (!string.IsNullOrEmpty(rootInspectErr))
            {
                result.FailedStage = "準備首頁與目錄權限";
                result.Error = rootInspectErr;
                return result;
            }

            if (options.PreserveExistingHomepage)
            {
                if (existing.State != AssignedAccessState.None)
                {
                    result.FailedStage = "操作資格檢查";
                    result.Error = "目前電腦已存在專用模式設定，無法使用「依原設定重新啟用」。";
                    return result;
                }
                if (!diskLoad.IsValid)
                {
                    result.FailedStage = "設定檔驗證";
                    result.Error = "找不到有效的已儲存設定檔，無法依原設定重新啟用：" + (diskLoad.Error ?? "settings.json 不存在或損壞");
                    return result;
                }
                if (!string.Equals(diskLoad.PersistedHomepageMode, homepageMode, StringComparison.OrdinalIgnoreCase))
                {
                    result.FailedStage = "設定檔驗證";
                    result.Error = "重新啟用的首頁模式與已儲存設定檔不一致，已停止套用。";
                    return result;
                }
                if (options.PendingWebsiteSource != null || !string.IsNullOrWhiteSpace(options.PendingCustomHtmlPath))
                {
                    result.FailedStage = "操作資格檢查";
                    result.Error = "「依原設定重新啟用」不可帶入新的待匯入來源。";
                    return result;
                }
            }
            else
            {
                if (existing.State == AssignedAccessState.None)
                {
                    if (diskLoad.IsValid)
                    {
                        result.FailedStage = "操作資格檢查";
                        result.Error = "偵測到先前保留的有效設定與資料；請重新啟動程式，選擇「依原設定重新啟用」或先執行「清除資料，重新設定」。";
                        return result;
                    }
                    if (!rootIsEmpty)
                    {
                        result.FailedStage = "操作資格檢查";
                        result.Error = "正式 Kiosk 資料夾設定檔無法確認且仍有舊資料；請先自行備份並執行「清除資料，重新設定」後再套用。";
                        return result;
                    }
                }
                else if (existing.State == AssignedAccessState.ManagedByKioskSetup)
                {
                    if (!diskLoad.IsValid && !rootIsEmpty)
                    {
                        result.FailedStage = "操作資格檢查";
                        result.Error = "正式 Kiosk 資料夾的設定檔遺失或損壞且仍有舊資料；請先自行備份並執行「清除資料，重新設定」，重開後再完整套用。";
                        return result;
                    }
                }
            }

            bool isModeSwitch = !options.PreserveExistingHomepage &&
                diskLoad.IsValid &&
                !string.Equals(diskLoad.PersistedHomepageMode, homepageMode, StringComparison.OrdinalIgnoreCase);
            bool hasNewWebsiteSource = !options.PreserveExistingHomepage &&
                KioskSettings.IsWebsiteMode(homepageMode) &&
                options.PendingWebsiteSource != null;
            bool hasNewCustomHtmlSource = !options.PreserveExistingHomepage &&
                KioskSettings.IsCustomHtmlMode(homepageMode) &&
                !string.IsNullOrWhiteSpace(options.PendingCustomHtmlPath);
            bool shouldReplaceWholeWebsite = !options.PreserveExistingHomepage &&
                (options.ReplaceWholeWebsite || isModeSwitch || hasNewWebsiteSource || hasNewCustomHtmlSource);

            string startUri = KioskAccess.GetHomepageFileUri(dir);
            string requiredAllowRule = KioskAccess.GetRequiredAllowlistRule(dir, homepageMode);
            result.AppliedStartUri = startUri;
            result.AppliedRequiredAllowlistRule = requiredAllowRule;

            List<string> externalAllowlist = new List<string>();
            if (options.FinalAllowlist != null)
            {
                // Treat any caller-supplied FinalAllowlist strictly as external rules (HTTP/HTTPS only);
                // NEVER trust caller list[0] for local file: authority!
                externalAllowlist.AddRange(options.FinalAllowlist);
            }
            else
            {
                WhitelistSummary built = WhitelistManager.BuildSummary(dir, options.Settings);
                if (built.ExceedsLimit || built.HasInvalidRules)
                {
                    result.FailedStage = built.ExceedsLimit ? "白名單上限檢查" : "白名單格式檢查";
                    result.Error = built.ValidationError;
                    return result;
                }
                externalAllowlist.AddRange(built.ExternalMergedRules);
            }

            try
            {
                KioskEdgePolicy.NormalizeAndValidateAllowlist(requiredAllowRule, externalAllowlist);
            }
            catch (Exception ex)
            {
                result.FailedStage = "白名單驗證";
                result.Error = ex.Message;
                return result;
            }

            // Pre-validate homepage prerequisites & target path safety BEFORE mutating machine registry or files.
            try
            {
                if (Directory.Exists(dir) && LauncherManager.IsReparsePoint(dir))
                {
                    throw new IOException("目標 Kiosk 根目錄為目錄連接點或符號連結，拒絕套用：" + dir);
                }
                if (options.WriteHomepageAction == null)
                {
                    if (options.PreserveExistingHomepage)
                    {
                        if (!LauncherManager.HasValidWebsiteEntry(dir))
                        {
                            throw new FileNotFoundException(
                                "找不到有效的既有首頁入口 website\\index.html，無法依原設定重新啟用（已停止，不自動生成或置換）。",
                                KioskAccess.GetHomepageFilePath(dir));
                        }
                    }
                    else if (KioskSettings.IsWebsiteMode(homepageMode))
                    {
                        if (options.PendingWebsiteSource != null)
                        {
                            if (options.PendingWebsiteSource.SourceKind == WebsiteImportSourceKind.Folder)
                            {
                                LauncherManager.ValidateWebsiteFolderSource(options.PendingWebsiteSource.SourcePath, dir);
                            }
                            else
                            {
                                LauncherManager.ValidateWebsiteZipSource(options.PendingWebsiteSource.SourcePath, dir);
                            }
                        }
                        else if (isModeSwitch || !diskLoad.IsValid)
                        {
                            throw new FileNotFoundException(
                                "目前為完整本地網站模式，請先於「首頁設計」選擇要匯入的網站資料夾或 ZIP 壓縮檔。",
                                KioskAccess.GetHomepageFilePath(dir));
                        }
                        else if (!LauncherManager.HasValidWebsiteEntry(dir))
                        {
                            throw new FileNotFoundException(
                                "目前為完整本地網站模式，但找不到網站入口 website\\index.html，請先於「首頁設計」匯入網站資料夾或 ZIP 壓縮檔。",
                                KioskAccess.GetHomepageFilePath(dir));
                        }
                    }
                    else if (KioskSettings.IsCustomHtmlMode(homepageMode))
                    {
                        if (!string.IsNullOrWhiteSpace(options.PendingCustomHtmlPath))
                        {
                            if (!File.Exists(options.PendingCustomHtmlPath))
                            {
                                throw new FileNotFoundException("找不到待匯入的自訂 HTML 檔案。", options.PendingCustomHtmlPath);
                            }
                            LauncherManager.EnsurePathIsNotReparsePoint(options.PendingCustomHtmlPath, "來源 HTML 檔案");
                        }
                        else if (isModeSwitch || !diskLoad.IsValid)
                        {
                            throw new FileNotFoundException(
                                "目前為自訂 HTML 模式，請先於「首頁設計」選擇要匯入的自訂 HTML 檔案。",
                                KioskAccess.GetHomepageFilePath(dir));
                        }
                        else if (!LauncherManager.HasValidWebsiteEntry(dir))
                        {
                            throw new FileNotFoundException(
                                "目前為自訂 HTML 模式，但找不到首頁入口 website\\index.html，請先於「首頁設計」匯入。",
                                KioskAccess.GetHomepageFilePath(dir));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                result.FailedStage = "準備首頁與目錄權限";
                result.Error = ex.Message;
                return result;
            }

            // Execute deferred deletion of empty machine URLBlocklist only after AA query and all validations passed.
            if (shouldDeleteEmptyMachineUrlBlocklist)
            {
                try
                {
                    result.DeletedEmptyMachineUrlBlocklist = KioskEdgePolicy.DeleteEmptyMachineUrlBlocklist();
                    log("  已於前置驗證通過後移除整機空白 URLBlocklist 機碼。");
                }
                catch (Exception ex)
                {
                    result.FailedStage = "整機政策預檢";
                    result.Error = "移除空白 URLBlocklist 機碼失敗：" + ex.Message;
                    return result;
                }
            }

            // Step 4: Prepare directory ACL and unified website\index.html homepage content.
            log("[步驟 3/7] 建立 Kiosk 目錄、設定 ACL 並準備首頁內容...");
            try
            {
                Directory.CreateDirectory(dir);
                KioskAccess.PrepareKioskDirectoryAcl(dir);
                if (options.WriteHomepageAction != null)
                {
                    options.WriteHomepageAction(dir);
                }
                else if (options.PreserveExistingHomepage)
                {
                    if (!LauncherManager.HasValidWebsiteEntry(dir))
                    {
                        throw new FileNotFoundException(
                            "執行期間偵測到既有首頁入口 website\\index.html 缺失或不可用，已停止重新啟用（不自動生成或置換）。",
                            KioskAccess.GetHomepageFilePath(dir));
                    }
                    log("  依原設定重新啟用：已確認並保留既有 website 與 index.html。");
                }
                else if (KioskSettings.IsWebsiteMode(homepageMode))
                {
                    if (options.PendingWebsiteSource != null)
                    {
                        log("  正在以暫存置換方式部署完整本地網站至 website 目錄...");
                        LauncherManager.DeployWebsiteFromSource(options.PendingWebsiteSource, dir);
                    }
                    else if (!LauncherManager.HasValidWebsiteEntry(dir))
                    {
                        throw new FileNotFoundException(
                            "目前為完整本地網站模式，但找不到網站入口 website\\index.html，請先於「首頁設計」匯入網站資料夾或 ZIP 壓縮檔。",
                            KioskAccess.GetHomepageFilePath(dir));
                    }
                }
                else if (KioskSettings.IsCustomHtmlMode(homepageMode))
                {
                    if (!string.IsNullOrWhiteSpace(options.PendingCustomHtmlPath))
                    {
                        log("  正在以暫存置換方式部署自訂 HTML 至 website\\index.html...");
                        LauncherManager.DeployCustomHtmlHomepage(options.PendingCustomHtmlPath, dir);
                    }
                    else if (!LauncherManager.HasValidWebsiteEntry(dir))
                    {
                        throw new FileNotFoundException(
                            "目前為自訂 HTML 模式，但找不到首頁入口 website\\index.html，請先於「首頁設計」匯入。",
                            KioskAccess.GetHomepageFilePath(dir));
                    }
                }
                else
                {
                    if (shouldReplaceWholeWebsite)
                    {
                        log("  正在以暫存置換方式建立內建範本首頁至 website\\index.html...");
                        LauncherManager.DeployTemplateHomepage(dir, options.Settings);
                    }
                    else if (options.OverwriteHomepage || !LauncherManager.HasValidWebsiteEntry(dir))
                    {
                        log("  正在更新內建範本首頁 website\\index.html（保留 website 內其他檔案）...");
                        LauncherManager.WriteTemplateHomepage(dir, options.Settings);
                    }
                }
                result.HomepagePrepared = true;
            }
            catch (Exception ex)
            {
                result.FailedStage = "準備首頁與目錄權限";
                result.Error = ex.Message;
                return result;
            }

            // Step 5: Apply Assigned Access via one-shot SYSTEM task.
            log("[步驟 4/7] 透過一次性 SYSTEM 工作套用 Assigned Access...");
            KioskAccessResult applied = KioskAccess.Apply(
                edgePath,
                startUri,
                options.Settings.IdleTimeoutMinutes,
                options.Settings.DisplayName,
                options.Settings.EdgeScalePercent);
            result.AccessResult = applied;

            if (!applied.Ok || applied.State != AssignedAccessState.ManagedByKioskSetup)
            {
                result.FailedStage = "套用 Assigned Access";
                result.Error = applied.Error ?? "套用失敗或讀回設定與預期不符。";
                return result;
            }
            result.AssignedAccessApplied = true;
            if (string.IsNullOrWhiteSpace(applied.KioskSid))
            {
                result.FailedStage = "辨識目標帳號/SID";
                result.Error = "Assigned Access 已套用，但無法唯一確認 Kiosk 目標帳號/SID，已停止寫入 GPO。請檢查診斷資訊後處理。";
                return result;
            }
            result.KioskAccount = applied.KioskAccount;
            result.KioskSid = applied.KioskSid;
            log(string.Format("  已確認目標帳號：{0} ({1})", applied.KioskAccount ?? "?", applied.KioskSid));

            // Step 6: Save per-user GPO and read back verify (distinguish write vs read-back vs verification failures).
            log("[步驟 5/7] 寫入並讀回確認目標帳號專用 Edge GPO...");
            try
            {
                KioskEdgePolicy.ApplyPolicies(applied.KioskSid, requiredAllowRule, externalAllowlist);
                result.GpoWriteSucceeded = true;
            }
            catch (Exception ex)
            {
                result.FailedStage = "寫入使用者 GPO";
                result.Error = ex.Message;
                return result;
            }

            EdgePolicySnapshot snap;
            try
            {
                snap = KioskEdgePolicy.ReadPolicies(applied.KioskSid);
                result.PolicySnapshot = snap;
            }
            catch (Exception ex)
            {
                result.FailedStage = "GPO 讀回檢查";
                result.Error = "使用者 GPO 已寫入，但讀回檢查時發生錯誤：" + ex.Message;
                return result;
            }

            string verifyErr = Program.VerifyAppliedPolicies(snap, requiredAllowRule, externalAllowlist);
            if (verifyErr != null)
            {
                result.FailedStage = "GPO 讀回驗證";
                result.Error = verifyErr;
                return result;
            }
            result.GpoReadBackVerified = true;

            // Step 7: gpupdate /force.
            log("[步驟 6/7] 執行 gpupdate /force...");
            try
            {
                GpUpdateResult gp = KioskEdgePolicy.RunGpUpdate();
                result.GpUpdate = gp;
                if (gp.ExitCode != 0)
                {
                    result.FailedStage = "更新群組原則 (gpupdate)";
                    result.Error = string.Format("gpupdate /force 傳回非零結束碼 {0}：{1}",
                        gp.ExitCode, (gp.StandardError ?? string.Empty).Trim());
                    return result;
                }
                result.GpUpdateSucceeded = true;
            }
            catch (Exception ex)
            {
                result.FailedStage = "更新群組原則 (gpupdate)";
                result.Error = ex.Message;
                return result;
            }

            if (!applied.CleanupSucceeded)
            {
                result.FailedStage = "暫存排程清除";
                result.Error = "Assigned Access 已設定，但暫存工作或目錄清除失敗：" + (applied.CleanupError ?? "未知錯誤");
                return result;
            }

            // Save teacher settings JSON.
            log("[步驟 7/7] 儲存教師設定檔 settings.json...");
            try
            {
                KioskSettings.Save(KioskSettings.GetSettingsPath(dir), options.Settings);
                result.SettingsSaved = true;
            }
            catch (Exception ex)
            {
                result.FailedStage = "儲存設定檔";
                result.Error = ex.Message;
                return result;
            }

            // Optional admin desktop shortcut.
            if (options.Settings.CreateDesktopShortcut)
            {
                try
                {
                    string desktop = GetAdminDesktopPath();
                    result.ShortcutPath = CreateLibraryFolderShortcut(desktop, dir);
                    result.ShortcutCreated = true;
                    log("  已建立管理員桌面捷徑：" + result.ShortcutPath);
                }
                catch (Exception ex)
                {
                    result.ShortcutError = ex.Message;
                    log("  注意：建立桌面捷徑失敗：" + ex.Message);
                }
            }

            result.Ok = true;
            log("套用完成。不會自動重新開機，請教師確認後自行選擇是否立即重啟。");
            return result;
        }

        public static KioskRemoveResult RemoveKiosk(KioskRemoveOptions options)
        {
            KioskRemoveResult result = new KioskRemoveResult();
            Action<string> log = options.Log ?? delegate { };

            if (!KioskAccess.IsAdministrator())
            {
                result.FailedStage = "權限檢查";
                result.Error = "必須以系統管理員身分執行才能解除 Kiosk。";
                return result;
            }

            string dir = string.IsNullOrWhiteSpace(options.KioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(options.KioskDirectory);

            log("[步驟 1/5] 查詢目前 Windows Assigned Access 狀態...");
            KioskAccessResult existing = KioskAccess.Query();
            result.AccessResult = existing;
            if (!existing.Ok)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = existing.Error ?? "查詢 Assigned Access 失敗。";
                return result;
            }
            if (!existing.CleanupSucceeded)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = "查詢後暫存工作清除失敗：" + (existing.CleanupError ?? "未知錯誤");
                return result;
            }
            if (existing.State == AssignedAccessState.None)
            {
                if (!string.IsNullOrWhiteSpace(options.ExpectedSidOverride))
                {
                    result.FailedStage = "參數驗證";
                    result.Error = "目前無 Assigned Access 設定，拒絕透過 remove 異動指定 SID 的 GPO。";
                    return result;
                }
                result.NothingToRemove = true;
                result.Ok = true;
                log("目前沒有 Assigned Access 設定。");
                return result;
            }
            if (existing.State == AssignedAccessState.ExternalKiosk)
            {
                result.FailedStage = "外部 Kiosk 保護";
                result.Error = "偵測到外部或舊式 Kiosk 設定，拒絕自動解除。請依原流程人工解除。";
                return result;
            }
            if (string.IsNullOrWhiteSpace(existing.KioskSid))
            {
                result.FailedStage = "辨識目標帳號/SID";
                result.Error = "偵測為本工具建立的 Kiosk，但無法確認目標 SID。拒絕略過 GPO 撤回或直接解除 Assigned Access。";
                return result;
            }
            if (!string.IsNullOrWhiteSpace(options.ExpectedSidOverride) &&
                !string.Equals(options.ExpectedSidOverride.Trim(), existing.KioskSid, StringComparison.OrdinalIgnoreCase))
            {
                result.FailedStage = "SID 核對";
                result.Error = string.Format("指定的 SID '{0}' 與實際確認的 Kiosk SID '{1}' 不符，已中止。",
                    options.ExpectedSidOverride.Trim(), existing.KioskSid);
                return result;
            }

            string targetSid = existing.KioskSid;
            result.KioskSid = targetSid;

            log("[步驟 2/5] 撤回目標帳號的三項 Edge GPO 政策 (" + targetSid + ")...");
            try
            {
                result.PolicyRemoveResult = KioskEdgePolicy.RemovePolicies(targetSid);
                EdgePolicySnapshot postSnap = KioskEdgePolicy.ReadPolicies(targetSid);
                string verifyErr = Program.VerifyRemovedPolicies(postSnap);
                if (verifyErr != null)
                {
                    result.FailedStage = "GPO 撤回驗證";
                    result.Error = verifyErr;
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.FailedStage = "撤回使用者 GPO";
                result.Error = ex.Message;
                return result;
            }

            log("[步驟 3/5] 解除 Windows Assigned Access...");
            KioskAccessResult cleared = KioskAccess.Clear();
            result.AccessResult = cleared;
            if (!cleared.Ok)
            {
                result.FailedStage = "解除 Assigned Access";
                result.Error = cleared.Error ?? "解除 Assigned Access 失敗。";
                return result;
            }

            log("[步驟 4/5] 執行 gpupdate /force...");
            try
            {
                GpUpdateResult gp = KioskEdgePolicy.RunGpUpdate();
                result.GpUpdate = gp;
                if (gp.ExitCode != 0)
                {
                    result.FailedStage = "更新群組原則 (gpupdate)";
                    result.Error = string.Format("gpupdate /force 傳回非零結束碼 {0}：{1}",
                        gp.ExitCode, (gp.StandardError ?? string.Empty).Trim());
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.FailedStage = "更新群組原則 (gpupdate)";
                result.Error = ex.Message;
                return result;
            }

            if (!cleared.CleanupSucceeded)
            {
                result.FailedStage = "暫存排程清除";
                result.Error = "Assigned Access 已解除，但暫存工作或目錄清除失敗：" + (cleared.CleanupError ?? "未知錯誤");
                return result;
            }

            result.NativeRemoveSucceeded = true;

            if (!options.KeepData)
            {
                log("[步驟 5/5] 清除本工具產生的首頁、設定檔、空目錄與符合條件的桌面捷徑...");
                string desktopDir = null;
                try
                {
                    desktopDir = GetAdminDesktopPath();
                }
                catch (Exception ex)
                {
                    result.DataCleanupFailed = true;
                    result.DataCleanupError = "無法取得管理員桌面路徑：" + ex.Message;
                    log("  注意：" + result.DataCleanupError);
                }

                CleanupGeneratedFiles(dir, desktopDir, result, log);
                if (result.DataCleanupFailed)
                {
                    result.Ok = false;
                    result.FailedStage = "資料清除";
                    result.Error = "專用模式已解除，資料清除未完成：" + result.DataCleanupError;
                    log("警告：" + result.Error);
                    return result;
                }
            }
            else
            {
                log("[步驟 5/5] 已依選擇保留首頁、設定檔與桌面捷徑。");
            }

            result.Ok = true;
            log("解除完成。請教師確認後自行重新開機以回復正常 Windows 登入。");
            return result;
        }

        internal static void CleanupGeneratedFiles(
            string kioskDirectory,
            string desktopDirectory,
            KioskRemoveResult result,
            Action<string> log)
        {
            List<string> cleanupErrors = new List<string>();
            if (!string.IsNullOrEmpty(result.DataCleanupError))
            {
                cleanupErrors.Add(result.DataCleanupError);
            }

            bool rootIsReparsePoint = Directory.Exists(kioskDirectory) && LauncherManager.IsReparsePoint(kioskDirectory);
            if (rootIsReparsePoint)
            {
                string err = "偵測到 Kiosk 根目錄為目錄連接點或符號連結，基於安全考量已停止清除其內資料：" + kioskDirectory;
                cleanupErrors.Add(err);
                if (log != null) log("  錯誤：" + err);
            }
            else
            {
                bool isDefaultKioskDir = string.Equals(
                    NormalizeDirectoryPath(kioskDirectory),
                    NormalizeDirectoryPath(KioskAccess.GetDefaultKioskDirectory()),
                    StringComparison.OrdinalIgnoreCase);

                // Official Kiosk root manages settings.json + website\ (keeps root index.html and unrelated files).
                // Non-default CLI --dir keeps the original fixed-filename contract (index.html, settings.json) and NEVER recursively deletes website\.
                string[] managedFiles = isDefaultKioskDir
                    ? new string[] { "settings.json" }
                    : new string[] { "index.html", "settings.json" };
                for (int i = 0; i < managedFiles.Length; i++)
                {
                    string fullPath = Path.Combine(kioskDirectory, managedFiles[i]);
                    try
                    {
                        if (File.Exists(fullPath))
                        {
                            LauncherManager.EnsurePathIsNotReparsePoint(fullPath, "受管理檔案 " + managedFiles[i]);
                            File.Delete(fullPath);
                            result.DeletedFiles.Add(fullPath);
                            if (log != null) log("  已刪除：" + fullPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        string err = string.Format("刪除檔案 {0} 失敗：{1}", managedFiles[i], ex.Message);
                        cleanupErrors.Add(err);
                        if (log != null) log("  錯誤：" + err);
                    }
                }

                // Recursive deletion of website\ is strictly limited to the official default Kiosk root directory.
                string websiteDir = KioskAccess.GetWebsiteDirectory(kioskDirectory);
                if (Directory.Exists(websiteDir))
                {
                    if (isDefaultKioskDir)
                    {
                        try
                        {
                            LauncherManager.SafeDeleteDirectoryTree(websiteDir);
                            result.DeletedWebsiteDirectory = true;
                            if (log != null) log("  已刪除網站目錄：" + websiteDir);
                        }
                        catch (Exception ex)
                        {
                            string err = "刪除網站目錄 website 失敗：" + ex.Message;
                            cleanupErrors.Add(err);
                            if (log != null) log("  錯誤：" + err);
                        }
                    }
                    else
                    {
                        if (log != null) log("  非預設 Kiosk 根目錄，依安全邊界不遞迴刪除 website 目錄：" + websiteDir);
                    }
                }

                try
                {
                    if (Directory.Exists(kioskDirectory))
                    {
                        LauncherManager.EnsurePathIsNotReparsePoint(kioskDirectory, "Kiosk 根目錄");
                        if (Directory.GetFileSystemEntries(kioskDirectory).Length == 0)
                        {
                            Directory.Delete(kioskDirectory, false);
                            result.DeletedEmptyDirectory = true;
                            if (log != null) log("  已刪除空目錄：" + kioskDirectory);
                        }
                        else
                        {
                            if (log != null) log("  目錄仍有其他檔案，已保留目錄：" + kioskDirectory);
                        }
                    }
                }
                catch (Exception ex)
                {
                    string err = "刪除空目錄失敗：" + ex.Message;
                    cleanupErrors.Add(err);
                    if (log != null) log("  錯誤：" + err);
                }
            }

            if (!string.IsNullOrWhiteSpace(desktopDirectory))
            {
                try
                {
                    string note;
                    result.DeletedShortcut = RemoveLibraryFolderShortcutIfMatches(desktopDirectory, kioskDirectory, out note);
                    result.ShortcutNote = note;
                    if (log != null && !string.IsNullOrEmpty(note)) log("  " + note);
                }
                catch (Exception ex)
                {
                    string err = "檢查或移除桌面捷徑失敗：" + ex.Message;
                    result.ShortcutNote = err;
                    cleanupErrors.Add(err);
                    if (log != null) log("  錯誤：" + err);
                }
            }

            if (cleanupErrors.Count > 0)
            {
                result.DataCleanupFailed = true;
                result.DataCleanupError = string.Join("；", cleanupErrors.ToArray());
            }
        }

        public static KioskUpdateWhitelistResult UpdateWhitelistOnly(
            string kioskDirectory,
            KioskSettings settings,
            Action<string> log)
        {
            return UpdateWhitelistOnly(kioskDirectory, settings, log, false);
        }

        public static KioskUpdateWhitelistResult UpdateWhitelistOnly(
            string kioskDirectory,
            KioskSettings settings,
            Action<string> log,
            bool settingsAlreadySaved)
        {
            KioskUpdateWhitelistResult result = new KioskUpdateWhitelistResult();
            result.SettingsSaved = settingsAlreadySaved;
            Action<string> emit = log ?? delegate { };

            if (settings == null)
            {
                result.FailedStage = "參數檢查";
                result.Error = "設定內容不可為空。";
                return result;
            }

            if (!KioskAccess.IsAdministrator())
            {
                result.FailedStage = "權限檢查";
                result.Error = "必須以系統管理員身分執行才能更新目標帳號的 GPO 白名單。";
                return result;
            }

            string dir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectory);

            string mode;
            if (!KioskSettings.TryParseHomepageMode(settings.HomepageMode, out mode))
            {
                result.FailedStage = "參數檢查";
                result.Error = "首頁模式無效：" + (settings.HomepageMode ?? "<null>");
                return result;
            }
            settings.HomepageMode = mode;

            KioskSettingsLoadResult diskLoad = KioskSettings.LoadWithStatus(KioskSettings.GetSettingsPath(dir));
            if (!diskLoad.IsValid)
            {
                result.FailedStage = "設定檔驗證";
                result.Error = "尚未找到有效的已儲存設定檔 settings.json，無法單獨更新白名單：" + (diskLoad.Error ?? "請先執行完整套用或清除重設");
                return result;
            }
            if (!string.Equals(diskLoad.PersistedHomepageMode, mode, StringComparison.OrdinalIgnoreCase))
            {
                result.FailedStage = "模式核對";
                result.Error = "目前表單的首頁模式與已儲存設定不一致（尚有未完成的首頁切換），禁止單獨更新白名單。請改選「更新首頁與白名單」或「完整套用所有設定」。";
                return result;
            }

            WhitelistSummary summary = WhitelistManager.BuildSummary(dir, settings);
            if (summary.ExceedsLimit || summary.HasInvalidRules)
            {
                result.FailedStage = summary.ExceedsLimit ? "白名單上限檢查" : "白名單格式檢查";
                result.Error = summary.ValidationError;
                return result;
            }
            string requiredAllowRule = KioskAccess.GetRequiredAllowlistRule(dir, mode);
            try
            {
                KioskEdgePolicy.NormalizeAndValidateAllowlist(requiredAllowRule, summary.ExternalMergedRules);
            }
            catch (Exception ex)
            {
                result.FailedStage = "白名單驗證";
                result.Error = ex.Message;
                return result;
            }

            emit("[步驟 1/4] 查詢現行 Assigned Access 以重新確認實際 Kiosk 帳號/SID...");
            KioskAccessResult existing = KioskAccess.Query();
            if (!existing.Ok || !existing.CleanupSucceeded)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = existing.Error ?? existing.CleanupError ?? "查詢 Assigned Access 失敗。";
                return result;
            }
            if (existing.State != AssignedAccessState.ManagedByKioskSetup)
            {
                result.FailedStage = "Kiosk 狀態檢查";
                result.Error = existing.State == AssignedAccessState.ExternalKiosk
                    ? "偵測到外部 Kiosk，拒絕修改其 GPO。"
                    : "目前尚未啟用本工具管理的 Kiosk，請先執行「完整套用所有設定」。";
                return result;
            }
            if (string.IsNullOrWhiteSpace(existing.KioskSid))
            {
                result.FailedStage = "辨識目標帳號/SID";
                result.Error = "無法唯一確認目前 Kiosk 目標 SID，拒絕寫入 GPO。";
                return result;
            }

            // Guard: refuse to write candidate whitelist if live Assigned Access startup URI does not match unified entry.
            string liveArgs = KioskAccess.ExtractEdgeArgumentsFromXml(existing.ConfigurationXml);
            string liveStartUri = KioskAccess.ExtractKioskStartUrlFromArguments(liveArgs);
            if (string.IsNullOrWhiteSpace(liveStartUri))
            {
                result.FailedStage = "首頁路徑核對";
                result.Error = "無法從目前 Assigned Access 設定解析實際啟動首頁 URI，已停止單獨更新白名單。請先查看「系統診斷」，或改選「完整套用所有設定」明確重新套用。";
                return result;
            }
            string expectedUnifiedUri = KioskAccess.GetHomepageFileUri(dir);
            if (!KioskAccess.IsOfficialUnifiedStartUri(dir, liveStartUri))
            {
                result.FailedStage = "首頁路徑核對";
                result.Error = string.Format(
                    "目前啟用的首頁路徑（{0}）不符合本版統一入口（{1}）。請先依原流程解除後再重新套用，或改選「完整套用所有設定」。",
                    liveStartUri,
                    expectedUnifiedUri);
                return result;
            }

            result.KioskAccount = existing.KioskAccount;
            result.KioskSid = existing.KioskSid;
            emit(string.Format("  已確認目標帳號：{0} ({1})", existing.KioskAccount ?? "?", existing.KioskSid));

            emit("[步驟 2/4] 完整替換三項 Edge GPO 政策（含清除舊編號）...");
            try
            {
                KioskEdgePolicy.ApplyPolicies(existing.KioskSid, requiredAllowRule, summary.ExternalMergedRules);
                result.GpoWriteSucceeded = true;
            }
            catch (Exception ex)
            {
                result.FailedStage = "寫入使用者 GPO";
                result.Error = ex.Message;
                return result;
            }

            EdgePolicySnapshot snap;
            try
            {
                snap = KioskEdgePolicy.ReadPolicies(existing.KioskSid);
                result.PolicySnapshot = snap;
            }
            catch (Exception ex)
            {
                result.FailedStage = "GPO 讀回檢查";
                result.Error = "使用者 GPO 已寫入，但讀回檢查時發生錯誤：" + ex.Message;
                return result;
            }

            string verifyErr = Program.VerifyAppliedPolicies(snap, requiredAllowRule, summary.ExternalMergedRules);
            if (verifyErr != null)
            {
                result.FailedStage = "GPO 讀回驗證";
                result.Error = verifyErr;
                return result;
            }
            result.GpoReadBackVerified = true;

            emit("[步驟 3/4] 執行 gpupdate /force...");
            try
            {
                GpUpdateResult gp = KioskEdgePolicy.RunGpUpdate();
                result.GpUpdate = gp;
                if (gp.ExitCode != 0)
                {
                    result.FailedStage = "更新群組原則 (gpupdate)";
                    result.Error = string.Format("gpupdate /force 傳回非零結束碼 {0}：{1}",
                        gp.ExitCode, (gp.StandardError ?? string.Empty).Trim());
                    return result;
                }
                result.GpUpdateSucceeded = true;
            }
            catch (Exception ex)
            {
                result.FailedStage = "更新群組原則 (gpupdate)";
                result.Error = ex.Message;
                return result;
            }

            if (!settingsAlreadySaved)
            {
                emit("[步驟 4/4] 儲存設定檔（不解除 Kiosk、不重建帳號）...");
                try
                {
                    KioskSettings.Save(KioskSettings.GetSettingsPath(dir), settings);
                    result.SettingsSaved = true;
                }
                catch (Exception ex)
                {
                    result.FailedStage = "儲存設定檔";
                    result.Error = ex.Message;
                    return result;
                }
            }
            else
            {
                emit("[步驟 4/4] 設定檔已於前階段完成儲存，略過重複寫入。");
                result.SettingsSaved = true;
            }

            result.Ok = true;
            emit(string.Format("白名單 GPO 更新完成（共 {0} 筆規則）。建議讓教師確認後重啟一次以立即生效。", summary.Count));
            return result;
        }

        public static void SaveSettingsOnly(
            string kioskDirectory,
            KioskSettings settings,
            bool applyAcl)
        {
            if (settings == null)
            {
                throw new ArgumentNullException("settings");
            }
            if (!KioskAccess.IsAdministrator())
            {
                throw new UnauthorizedAccessException("必須以系統管理員身分執行並確認目前專用模式狀態後，才能儲存正式設定檔。");
            }
            string mode;
            if (!KioskSettings.TryParseHomepageMode(settings.HomepageMode, out mode))
            {
                throw new ArgumentException("首頁模式無效：" + (settings.HomepageMode ?? "<null>"), "settings");
            }

            string dir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectory);
            LauncherManager.EnsurePathIsNotReparsePoint(dir, "Kiosk 根目錄");

            KioskSettingsLoadResult diskLoad = KioskSettings.LoadWithStatus(KioskSettings.GetSettingsPath(dir));
            if (!diskLoad.IsValid)
            {
                throw new InvalidOperationException("目前尚未完成首次套用或設定檔無效，不可僅儲存設定檔建立或覆寫設定。請先完成「完整套用所有設定」。");
            }
            if (!string.Equals(diskLoad.PersistedHomepageMode, mode, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("偵測到尚未套用的首頁模式切換，不可透過「僅儲存設定」提前寫入新模式。");
            }
            if ((KioskSettings.IsCustomHtmlMode(mode) || KioskSettings.IsWebsiteMode(mode)) &&
                !LauncherManager.HasValidWebsiteEntry(dir))
            {
                throw new FileNotFoundException("找不到有效的首頁入口 website\\index.html，無法僅儲存設定。", KioskAccess.GetHomepageFilePath(dir));
            }

            bool isFirstCreate = !Directory.Exists(dir);
            Directory.CreateDirectory(dir);
            if (isFirstCreate && applyAcl)
            {
                KioskAccess.PrepareKioskDirectoryAcl(dir);
            }
            KioskSettings.Save(KioskSettings.GetSettingsPath(dir), settings);
        }

        public static HomepageSaveResult SaveHomepageAndSettingsOnly(
            string kioskDirectory,
            KioskSettings settings,
            bool applyAclIfAdmin,
            WebsiteImportValidation pendingWebsiteSource,
            string pendingCustomHtmlPath,
            bool allowModeSwitchOrNewSource,
            KioskAccessResult verifiedAccess)
        {
            if (settings == null)
            {
                throw new ArgumentNullException("settings");
            }
            if (!KioskAccess.IsAdministrator())
            {
                throw new UnauthorizedAccessException("必須以系統管理員身分執行才能更新首頁。");
            }

            string mode;
            if (!KioskSettings.TryParseHomepageMode(settings.HomepageMode, out mode))
            {
                throw new ArgumentException("首頁模式無效：" + (settings.HomepageMode ?? "<null>"), "settings");
            }

            string dir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectory);
            LauncherManager.EnsurePathIsNotReparsePoint(dir, "Kiosk 根目錄");

            KioskSettingsLoadResult diskLoad = KioskSettings.LoadWithStatus(KioskSettings.GetSettingsPath(dir));
            if (!diskLoad.IsValid)
            {
                throw new InvalidOperationException("找不到有效的已儲存設定檔 settings.json，無法執行首頁更新。請先完成「完整套用所有設定」或「清除資料，重新設定」。");
            }

            KioskAccessResult liveAa = verifiedAccess ?? KioskAccess.Query();
            if (liveAa == null || !liveAa.Ok || !liveAa.CleanupSucceeded)
            {
                throw new InvalidOperationException(liveAa == null
                    ? "無法確認目前 Assigned Access 狀態。"
                    : (liveAa.Error ?? liveAa.CleanupError ?? "查詢 Assigned Access 失敗。"));
            }
            if (liveAa.State != AssignedAccessState.ManagedByKioskSetup)
            {
                throw new InvalidOperationException(liveAa.State == AssignedAccessState.ExternalKiosk
                    ? "偵測到外部專用模式設定，拒絕更新首頁。"
                    : "目前尚未啟用本工具管理的專用模式，不可單獨更新首頁。請由「套用設定」執行完整套用。");
            }
            string liveArgs = KioskAccess.ExtractEdgeArgumentsFromXml(liveAa.ConfigurationXml);
            string liveStartUri = KioskAccess.ExtractKioskStartUrlFromArguments(liveArgs);
            if (!KioskAccess.IsOfficialUnifiedStartUri(dir, liveStartUri))
            {
                throw new InvalidOperationException(string.Format(
                    "目前啟用的啟動入口（{0}）不符合本版統一入口（{1}），已停止更新首頁。",
                    string.IsNullOrWhiteSpace(liveStartUri) ? "<無法解析>" : liveStartUri,
                    KioskAccess.GetHomepageFileUri(dir)));
            }

            settings.HomepageMode = mode;
            settings.Normalize();

            bool isModeSwitch = !string.Equals(diskLoad.PersistedHomepageMode, mode, StringComparison.OrdinalIgnoreCase);
            bool hasNewSource =
                (KioskSettings.IsWebsiteMode(mode) && pendingWebsiteSource != null) ||
                (KioskSettings.IsCustomHtmlMode(mode) && !string.IsNullOrWhiteSpace(pendingCustomHtmlPath));

            if (!allowModeSwitchOrNewSource && (isModeSwitch || hasNewSource))
            {
                throw new InvalidOperationException("切換首頁模式或重新匯入來源必須一併更新白名單，不可使用「只更新首頁」。");
            }

            // Validate candidate whitelist consistently for BOTH A (same mode) and C (mode switch/new source) BEFORE any file/JSON side effect.
            WhitelistSummary candidateWl = WhitelistManager.BuildSummary(dir, settings);
            if (candidateWl.ExceedsLimit || candidateWl.HasInvalidRules)
            {
                throw new InvalidOperationException(candidateWl.ValidationError ?? "候選白名單規則無效，已停止更新首頁。");
            }
            string requiredRule = KioskAccess.GetRequiredAllowlistRule(dir, mode);
            KioskEdgePolicy.NormalizeAndValidateAllowlist(requiredRule, candidateWl.ExternalMergedRules);

            if (KioskSettings.IsCustomHtmlMode(mode))
            {
                if (!string.IsNullOrWhiteSpace(pendingCustomHtmlPath))
                {
                    if (!File.Exists(pendingCustomHtmlPath))
                    {
                        throw new FileNotFoundException("找不到待匯入的自訂 HTML 檔案。", pendingCustomHtmlPath);
                    }
                    LauncherManager.EnsurePathIsNotReparsePoint(pendingCustomHtmlPath, "來源 HTML 檔案");
                }
                else if (isModeSwitch || !LauncherManager.HasValidWebsiteEntry(dir))
                {
                    throw new FileNotFoundException(
                        "目前為自訂 HTML 模式，但尚未匯入自訂網頁檔或找不到 website\\index.html，請先於「首頁設計」選擇網頁檔。",
                        KioskAccess.GetHomepageFilePath(dir));
                }
            }
            else if (KioskSettings.IsWebsiteMode(mode))
            {
                if (pendingWebsiteSource != null)
                {
                    if (pendingWebsiteSource.SourceKind == WebsiteImportSourceKind.Folder)
                    {
                        LauncherManager.ValidateWebsiteFolderSource(pendingWebsiteSource.SourcePath, dir);
                    }
                    else
                    {
                        LauncherManager.ValidateWebsiteZipSource(pendingWebsiteSource.SourcePath, dir);
                    }
                }
                else if (isModeSwitch || !LauncherManager.HasValidWebsiteEntry(dir))
                {
                    throw new FileNotFoundException(
                        "目前為完整本地網站模式，但尚未匯入新來源或找不到 website\\index.html，請先匯入網站資料夾或 ZIP 壓縮檔。",
                        KioskAccess.GetHomepageFilePath(dir));
                }
            }

            HomepageSaveResult saveResult = new HomepageSaveResult();
            saveResult.AppliedMode = mode;
            saveResult.RequiredAllowlistRule = requiredRule;

            try
            {
                Directory.CreateDirectory(dir);
                if (applyAclIfAdmin && KioskAccess.IsAdministrator())
                {
                    KioskAccess.PrepareKioskDirectoryAcl(dir);
                }

                if (KioskSettings.IsTemplateMode(mode))
                {
                    if (isModeSwitch)
                    {
                        LauncherManager.DeployTemplateHomepage(dir, settings);
                    }
                    else
                    {
                        LauncherManager.WriteTemplateHomepage(dir, settings);
                    }
                }
                else if (KioskSettings.IsCustomHtmlMode(mode))
                {
                    if (!string.IsNullOrWhiteSpace(pendingCustomHtmlPath))
                    {
                        LauncherManager.DeployCustomHtmlHomepage(pendingCustomHtmlPath, dir);
                    }
                    else if (!LauncherManager.HasValidWebsiteEntry(dir))
                    {
                        throw new FileNotFoundException("找不到首頁入口 website\\index.html。", KioskAccess.GetHomepageFilePath(dir));
                    }
                }
                else if (KioskSettings.IsWebsiteMode(mode))
                {
                    if (pendingWebsiteSource != null)
                    {
                        LauncherManager.DeployWebsiteFromSource(pendingWebsiteSource, dir);
                    }
                    else if (!LauncherManager.HasValidWebsiteEntry(dir))
                    {
                        throw new FileNotFoundException("找不到首頁入口 website\\index.html。", KioskAccess.GetHomepageFilePath(dir));
                    }
                }
                saveResult.HomepageUpdated = true;
            }
            catch (Exception ex)
            {
                saveResult.Ok = false;
                saveResult.FailedStage = "更新首頁檔案";
                saveResult.Error = ex.Message;
                return saveResult;
            }

            try
            {
                KioskSettings.Save(KioskSettings.GetSettingsPath(dir), settings);
                saveResult.SettingsSaved = true;
            }
            catch (Exception ex)
            {
                saveResult.Ok = false;
                saveResult.FailedStage = "儲存設定檔";
                saveResult.Error = ex.Message;
                return saveResult;
            }

            saveResult.Ok = true;
            return saveResult;
        }

        /// <summary>
        /// Shared GUI-only full clear of the official Kiosk root directory contents.
        /// Always derives target strictly from KioskAccess.GetDefaultKioskDirectory(); never accepts CLI --dir.
        /// Keeps the root directory itself and never modifies Windows AA, GPO, local accounts, or admin desktop shortcuts.
        /// </summary>
        public static KioskFullClearResult ClearOfficialKioskDirectoryContents(Action<string> log)
        {
            KioskFullClearResult result = new KioskFullClearResult();
            Action<string> emit = log ?? delegate { };
            string officialDir = KioskAccess.GetDefaultKioskDirectory();
            result.TargetDirectory = officialDir;

            if (!KioskAccess.IsAdministrator())
            {
                result.FailedStage = "權限檢查";
                result.Error = "必須以系統管理員身分執行才能清除正式 Kiosk 資料夾內容。";
                return result;
            }

            emit("[步驟 1/2] 重新查詢目前 Windows Assigned Access 狀態...");
            KioskAccessResult aa;
            try
            {
                aa = KioskAccess.Query();
            }
            catch (Exception ex)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = ex.Message;
                return result;
            }

            if (!aa.Ok || !aa.CleanupSucceeded || aa.OutcomeIndeterminate)
            {
                result.FailedStage = "查詢 Assigned Access";
                result.Error = !aa.Ok
                    ? (aa.Error ?? "查詢 Assigned Access 失敗。")
                    : (aa.OutcomeIndeterminate
                        ? "Assigned Access 查詢結果不確定，基於安全考量拒絕清除。"
                        : ("暫存排程清除失敗：" + (aa.CleanupError ?? "未知錯誤")));
                return result;
            }

            if (aa.State == AssignedAccessState.ExternalKiosk)
            {
                result.FailedStage = "外部 Kiosk 保護";
                result.Error = "偵測到外部或舊式 Kiosk 設定，不開放本工具全清操作。";
                return result;
            }

            if (aa.State == AssignedAccessState.ManagedByKioskSetup)
            {
                string liveArgs = KioskAccess.ExtractEdgeArgumentsFromXml(aa.ConfigurationXml);
                string liveStartUri = KioskAccess.ExtractKioskStartUrlFromArguments(liveArgs);
                if (!KioskAccess.IsOfficialUnifiedStartUri(officialDir, liveStartUri))
                {
                    result.FailedStage = "啟動入口保護";
                    result.Error = "目前受管理的專用模式啟動入口不符合本版統一入口，不開放全清操作；請先依原流程解除。";
                    return result;
                }

                KioskSettingsLoadResult diskLoad = KioskSettings.LoadWithStatus(KioskSettings.GetSettingsPath(officialDir));
                if (diskLoad.IsValid)
                {
                    result.FailedStage = "設定檔狀態檢查";
                    result.Error = "目前專用模式已啟用且設定檔有效，不適用異常全清操作。";
                    return result;
                }
            }

            emit("[步驟 2/2] 安全清空正式 Kiosk 目錄內所有內容（保留根目錄本身，不異動 AA／GPO／捷徑）...");
            try
            {
                LauncherManager.SafeClearDirectoryContents(officialDir);
                result.Ok = true;
                emit("已完成正式 Kiosk 目錄內容清除：" + officialDir);
                return result;
            }
            catch (Exception ex)
            {
                result.FailedStage = "清除目錄內容";
                result.Error = ex.Message;
                emit("清除失敗：" + ex.Message);
                return result;
            }
        }

        public static void RestartComputer()
        {
            string shutdownExe = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = shutdownExe;
            psi.Arguments = "/r /t 0";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            Process.Start(psi);
        }

        private static string NormalizeDirectoryPath(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.Length > 3 && (full.EndsWith("\\") || full.EndsWith("/")))
            {
                full = full.TrimEnd('\\', '/');
            }
            return full;
        }

        private static void ReleaseComSafe(object comObj)
        {
            if (comObj != null && Marshal.IsComObject(comObj))
            {
                Marshal.FinalReleaseComObject(comObj);
            }
        }
    }
}

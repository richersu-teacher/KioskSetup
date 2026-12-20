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
        public bool DeletedEmptyMachineUrlBlocklist { get; set; }
        public bool ShortcutCreated { get; set; }
        public string ShortcutPath { get; set; }
        public string ShortcutError { get; set; }
        public KioskAccessResult AccessResult { get; set; }
        public EdgePolicySnapshot PolicySnapshot { get; set; }
        public GpUpdateResult GpUpdate { get; set; }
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
        public EdgePolicySnapshot PolicySnapshot { get; set; }
        public GpUpdateResult GpUpdate { get; set; }
    }

    /// <summary>
    /// Shared orchestration workflows invoked by both WinForms UI (MainForm) and CLI (Program).
    /// Reuses KioskAccess and KioskEdgePolicy directly without duplicating core native logic.
    /// </summary>
    public static class KioskWorkflow
    {
        public const string ShortcutFileName = "LibraryKiosk 首頁資料夾.lnk";
        public const string ShortcutDescription = "KioskSetup 建立的 LibraryKiosk 資料夾捷徑";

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

            // Step 1: One-shot preflight check on HKLM URLBlocklist.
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
                    try
                    {
                        result.DeletedEmptyMachineUrlBlocklist = KioskEdgePolicy.DeleteEmptyMachineUrlBlocklist();
                        log("  已移除整機空白 URLBlocklist 機碼。");
                    }
                    catch (Exception ex)
                    {
                        result.FailedStage = "整機政策預檢";
                        result.Error = "移除空白 URLBlocklist 機碼失敗：" + ex.Message;
                        return result;
                    }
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

            // Step 3: Build/validate allowlist before modifying files or OS state.
            string homepageUri = KioskAccess.GetHomepageFileUri(dir);
            List<string> allowlist = new List<string>();
            if (options.FinalAllowlist != null && options.FinalAllowlist.Count > 0)
            {
                allowlist.AddRange(options.FinalAllowlist);
            }
            else
            {
                allowlist.Add(homepageUri);
                for (int i = 0; i < options.Settings.ManualAllowlist.Count; i++)
                {
                    allowlist.Add(options.Settings.ManualAllowlist[i]);
                }
            }

            bool hasHomepageUri = false;
            for (int i = 0; i < allowlist.Count; i++)
            {
                if (string.Equals((allowlist[i] ?? string.Empty).Trim(), homepageUri, StringComparison.Ordinal))
                {
                    hasHomepageUri = true;
                    break;
                }
            }
            if (!hasHomepageUri)
            {
                allowlist.Insert(0, homepageUri);
            }

            List<string> normalizedAllowlist;
            try
            {
                normalizedAllowlist = KioskEdgePolicy.NormalizeAndValidateAllowlist(allowlist);
            }
            catch (Exception ex)
            {
                result.FailedStage = "白名單驗證";
                result.Error = ex.Message;
                return result;
            }

            // Step 4: Prepare directory ACL and homepage file (never overwrite with Batch A test page!).
            log("[步驟 3/7] 建立 Kiosk 目錄、設定 ACL 並寫入首頁...");
            try
            {
                Directory.CreateDirectory(dir);
                KioskAccess.PrepareKioskDirectoryAcl(dir);
                if (options.WriteHomepageAction != null)
                {
                    options.WriteHomepageAction(dir);
                }
                else
                {
                    string indexPath = Path.Combine(dir, "index.html");
                    if (string.Equals(options.Settings.HomepageMode, KioskSettings.ModeCustomHtml, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!File.Exists(indexPath))
                        {
                            throw new FileNotFoundException("目前為自訂 HTML 模式，但找不到 index.html，請先於「首頁設計」匯入。", indexPath);
                        }
                        // Custom HTML is preserved verbatim; never rewrite it.
                    }
                    else if (options.OverwriteHomepage || !File.Exists(indexPath))
                    {
                        LauncherManager.WriteTemplateHomepage(dir, options.Settings);
                    }
                }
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
                homepageUri,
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
            if (string.IsNullOrWhiteSpace(applied.KioskSid))
            {
                result.FailedStage = "辨識目標帳號/SID";
                result.Error = "Assigned Access 已套用，但無法唯一確認 Kiosk 目標帳號/SID，已停止寫入 GPO。請檢查診斷資訊後處理。";
                return result;
            }
            result.KioskAccount = applied.KioskAccount;
            result.KioskSid = applied.KioskSid;
            log(string.Format("  已確認目標帳號：{0} ({1})", applied.KioskAccount ?? "?", applied.KioskSid));

            // Step 6: Save per-user GPO and read back verify.
            log("[步驟 5/7] 寫入並讀回確認目標帳號專用 Edge GPO...");
            try
            {
                KioskEdgePolicy.ApplyPolicies(applied.KioskSid, normalizedAllowlist);
                EdgePolicySnapshot snap = KioskEdgePolicy.ReadPolicies(applied.KioskSid);
                result.PolicySnapshot = snap;
                string verifyErr = Program.VerifyAppliedPolicies(snap, normalizedAllowlist);
                if (verifyErr != null)
                {
                    result.FailedStage = "GPO 讀回驗證";
                    result.Error = verifyErr;
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.FailedStage = "寫入使用者 GPO";
                result.Error = ex.Message;
                return result;
            }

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

            string[] managedFiles = new string[] { "index.html", "settings.json" };
            for (int i = 0; i < managedFiles.Length; i++)
            {
                string fullPath = Path.Combine(kioskDirectory, managedFiles[i]);
                try
                {
                    if (File.Exists(fullPath))
                    {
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

            try
            {
                if (Directory.Exists(kioskDirectory))
                {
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
            KioskUpdateWhitelistResult result = new KioskUpdateWhitelistResult();
            Action<string> emit = log ?? delegate { };

            if (!KioskAccess.IsAdministrator())
            {
                result.FailedStage = "權限檢查";
                result.Error = "必須以系統管理員身分執行才能更新目標帳號的 GPO 白名單。";
                return result;
            }

            string dir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectory);

            WhitelistSummary summary = WhitelistManager.BuildSummary(dir, settings);
            if (summary.ExceedsLimit || summary.HasInvalidRules)
            {
                result.FailedStage = summary.ExceedsLimit ? "白名單上限檢查" : "白名單格式檢查";
                result.Error = summary.ValidationError;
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
                    : "目前尚未啟用本工具管理的 Kiosk，請先執行「套用 Kiosk 設定」。";
                return result;
            }
            if (string.IsNullOrWhiteSpace(existing.KioskSid))
            {
                result.FailedStage = "辨識目標帳號/SID";
                result.Error = "無法唯一確認目前 Kiosk 目標 SID，拒絕寫入 GPO。";
                return result;
            }

            result.KioskAccount = existing.KioskAccount;
            result.KioskSid = existing.KioskSid;
            emit(string.Format("  已確認目標帳號：{0} ({1})", existing.KioskAccount ?? "?", existing.KioskSid));

            emit("[步驟 2/4] 完整替換三項 Edge GPO 政策（含清除舊編號）...");
            try
            {
                KioskEdgePolicy.ApplyPolicies(existing.KioskSid, summary.FinalMergedRules);
                EdgePolicySnapshot snap = KioskEdgePolicy.ReadPolicies(existing.KioskSid);
                result.PolicySnapshot = snap;
                string verifyErr = Program.VerifyAppliedPolicies(snap, summary.FinalMergedRules);
                if (verifyErr != null)
                {
                    result.FailedStage = "GPO 讀回驗證";
                    result.Error = verifyErr;
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.FailedStage = "寫入使用者 GPO";
                result.Error = ex.Message;
                return result;
            }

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
            }
            catch (Exception ex)
            {
                result.FailedStage = "更新群組原則 (gpupdate)";
                result.Error = ex.Message;
                return result;
            }

            emit("[步驟 4/4] 儲存設定檔（不解除 Kiosk、不重建帳號）...");
            try
            {
                KioskSettings.Save(KioskSettings.GetSettingsPath(dir), settings);
            }
            catch (Exception ex)
            {
                result.FailedStage = "儲存設定檔";
                result.Error = ex.Message;
                return result;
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
            string dir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectory);
            bool isFirstCreate = !Directory.Exists(dir);
            Directory.CreateDirectory(dir);
            if (isFirstCreate && applyAcl)
            {
                KioskAccess.PrepareKioskDirectoryAcl(dir);
            }
            KioskSettings.Save(KioskSettings.GetSettingsPath(dir), settings);
        }

        public static void ImportCustomHtmlAndSaveSettings(
            string sourceHtmlPath,
            string kioskDirectory,
            KioskSettings settings,
            List<string> confirmedRules,
            bool applyAcl)
        {
            string dir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectory);
            bool isFirstCreate = !Directory.Exists(dir);
            Directory.CreateDirectory(dir);
            if (isFirstCreate && applyAcl)
            {
                KioskAccess.PrepareKioskDirectoryAcl(dir);
            }
            LauncherManager.CopyCustomHtmlVerbatim(sourceHtmlPath, dir);
            settings.HomepageMode = KioskSettings.ModeCustomHtml;
            settings.CustomHtmlConfirmedRules = confirmedRules ?? new List<string>();
            KioskSettings.Save(KioskSettings.GetSettingsPath(dir), settings);
        }

        public static void SaveHomepageAndSettingsOnly(
            string kioskDirectory,
            KioskSettings settings,
            bool applyAclIfAdmin)
        {
            string dir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : Path.GetFullPath(kioskDirectory);

            if (string.Equals(settings.HomepageMode, KioskSettings.ModeCustomHtml, StringComparison.OrdinalIgnoreCase))
            {
                string indexPath = Path.Combine(dir, "index.html");
                if (!File.Exists(indexPath))
                {
                    throw new FileNotFoundException(
                        "目前為自訂 HTML 模式，但找不到 index.html，請先於「首頁設計」匯入自訂網頁檔。",
                        indexPath);
                }
            }

            Directory.CreateDirectory(dir);
            if (applyAclIfAdmin && KioskAccess.IsAdministrator())
            {
                KioskAccess.PrepareKioskDirectoryAcl(dir);
            }

            if (string.Equals(settings.HomepageMode, KioskSettings.ModeTemplate, StringComparison.OrdinalIgnoreCase))
            {
                LauncherManager.WriteTemplateHomepage(dir, settings);
            }
            KioskSettings.Save(KioskSettings.GetSettingsPath(dir), settings);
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

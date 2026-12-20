using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace KioskSetup
{
    internal static class Program
    {
        private const int AttachParentProcess = -1;
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;
        private const uint FILE_TYPE_DISK = 0x0001;
        private const uint FILE_TYPE_CHAR = 0x0002;
        private const uint FILE_TYPE_PIPE = 0x0003;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetStdHandle(int nStdHandle, IntPtr hHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(IntPtr hFile);

        private static bool IsRedirectedStdHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return false;
            }
            uint type = GetFileType(handle);
            return type == FILE_TYPE_DISK || type == FILE_TYPE_PIPE;
        }

        private static bool HasUsableStdHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return false;
            }
            uint type = GetFileType(handle);
            return type == FILE_TYPE_DISK || type == FILE_TYPE_PIPE || type == FILE_TYPE_CHAR;
        }

        private static bool AttachParentConsoleIfNeeded()
        {
            IntPtr origOut = GetStdHandle(STD_OUTPUT_HANDLE);
            IntPtr origErr = GetStdHandle(STD_ERROR_HANDLE);
            bool outRedirected = IsRedirectedStdHandle(origOut);
            bool errRedirected = IsRedirectedStdHandle(origErr);

            if (HasUsableStdHandle(origOut) && HasUsableStdHandle(origErr))
            {
                return false;
            }

            if (!AttachConsole(AttachParentProcess))
            {
                return false;
            }

            if (outRedirected)
            {
                SetStdHandle(STD_OUTPUT_HANDLE, origOut);
            }
            if (errRedirected)
            {
                SetStdHandle(STD_ERROR_HANDLE, origErr);
            }
            return true;
        }

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
                return 0;
            }

            bool attachedConsole = AttachParentConsoleIfNeeded();

            // When stdout is piped/redirected (not attached directly to parent console),
            // emit clean UTF-8 without BOM; when writing directly to parent console,
            // keep the parent console's active codepage so CMD/PowerShell displays CJK cleanly.
            if (!attachedConsole)
            {
                try
                {
                    Console.OutputEncoding = new UTF8Encoding(false);
                }
                catch
                {
                    // Ignore if handle does not allow encoding change.
                }
            }

            try
            {
                return RunCli(args);
            }
            finally
            {
                try { Console.Out.Flush(); } catch { }
                try { Console.Error.Flush(); } catch { }
            }
        }

        private static int RunCli(string[] args)
        {
            if (IsHelpArg(args[0]))
            {
                PrintUsage();
                return 0;
            }

            string cmd = args[0].ToLowerInvariant();
            try
            {
                switch (cmd)
                {
                    case "status":
                        return CmdStatus(args);
                    case "gpo-read":
                        return CmdGpoRead(args);
                    case "remove":
                        return CmdRemove(args);
                    default:
                        Console.Error.WriteLine("Unknown or unsupported command: " + args[0]);
                        PrintUsage();
                        return 2;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR: " + ex.Message);
                if (ex.InnerException != null)
                {
                    Console.Error.WriteLine("INNER: " + ex.InnerException.Message);
                }
                return 1;
            }
        }

        private static int CmdStatus(string[] args)
        {
            string sidArg = GetOptionValue(args, "--sid");
            string dir = GetOptionValue(args, "--dir") ?? KioskAccess.GetDefaultKioskDirectory();
            string edgePath = KioskAccess.FindEdgeExecutablePath();

            Console.WriteLine("OS: " + KioskAccess.GetWindowsVersionInfo().FormatSummary());
            Console.WriteLine("OS Raw: " + Environment.OSVersion.VersionString);
            Console.WriteLine("64-bit Process: " + Environment.Is64BitProcess);
            Console.WriteLine("IsAdministrator: " + KioskAccess.IsAdministrator());
            Console.WriteLine("SystemDriveRoot: " + KioskAccess.GetSystemDriveRoot());
            Console.WriteLine("KioskDirectory: " + dir + " (Exists=" + Directory.Exists(dir) + ")");
            Console.WriteLine("HomepageURI: " + KioskAccess.GetHomepageFileUri(dir));
            Console.WriteLine("EdgePath: " + (edgePath ?? "<NOT FOUND>"));

            string targetSid = sidArg;
            int exitCode = 0;
            if (KioskAccess.IsAdministrator())
            {
                Console.WriteLine();
                Console.WriteLine("[Assigned Access]");
                KioskAccessResult aa = KioskAccess.Query();
                PrintAccessResult(aa);
                if (!aa.Ok || !aa.CleanupSucceeded)
                {
                    exitCode = 1;
                }
                if (string.IsNullOrEmpty(targetSid) &&
                    aa.Ok &&
                    aa.State == AssignedAccessState.ManagedByKioskSetup &&
                    !string.IsNullOrEmpty(aa.KioskSid))
                {
                    targetSid = aa.KioskSid;
                }
            }
            else
            {
                Console.WriteLine();
                Console.WriteLine("[Assigned Access] Skipped (requires Administrator).");
            }

            if (!string.IsNullOrEmpty(targetSid))
            {
                Console.WriteLine();
                Console.WriteLine("[User GPO] SID=" + targetSid);
                EdgePolicySnapshot snap = KioskEdgePolicy.ReadPolicies(targetSid);
                PrintPolicySnapshot(snap);
            }

            return exitCode;
        }

        private static int CmdGpoRead(string[] args)
        {
            string sid = RequireOptionValue(args, "--sid");
            EdgePolicySnapshot snap = KioskEdgePolicy.ReadPolicies(sid);
            PrintPolicySnapshot(snap);
            return 0;
        }

        private static int CmdRemove(string[] args)
        {
            if (!KioskAccess.IsAdministrator())
            {
                Console.Error.WriteLine("ERROR: 'remove' must be run as Administrator.");
                return 1;
            }

            string sidArg = GetOptionValue(args, "--sid");
            bool removeFiles = HasFlag(args, "--remove-files");
            string dir = GetOptionValue(args, "--dir") ?? KioskAccess.GetDefaultKioskDirectory();

            KioskRemoveOptions options = new KioskRemoveOptions();
            options.KioskDirectory = dir;
            options.ExpectedSidOverride = sidArg;
            options.KeepData = !removeFiles;
            options.Log = delegate(string msg) { Console.WriteLine(msg); };

            KioskRemoveResult res = KioskWorkflow.RemoveKiosk(options);
            if (res.AccessResult != null)
            {
                PrintAccessResult(res.AccessResult);
            }
            if (res.PolicyRemoveResult != null)
            {
                Console.WriteLine("RemovedAddressBarPolicy: " + res.PolicyRemoveResult.RemovedAddressBarPolicy);
                Console.WriteLine("RemovedBlocklist: " + res.PolicyRemoveResult.RemovedBlocklist);
                Console.WriteLine("RemovedAllowlist: " + res.PolicyRemoveResult.RemovedAllowlist);
                Console.WriteLine("HasOtherPoliciesRemaining: " + res.PolicyRemoveResult.HasOtherPoliciesRemaining);
                Console.WriteLine("SavedWithAddFlag: " + res.PolicyRemoveResult.SavedWithAddFlag);
            }
            if (res.NativeRemoveSucceeded && res.DataCleanupFailed)
            {
                Console.Error.WriteLine(string.Format("ERROR [{0}]: {1}", res.FailedStage ?? "資料清除", res.Error));
                return 1;
            }
            if (!res.Ok)
            {
                Console.Error.WriteLine(string.Format("ERROR [{0}]: {1}", res.FailedStage ?? "remove", res.Error));
                return 1;
            }
            return 0;
        }

        private static void PrintAccessResult(KioskAccessResult r)
        {
            Console.WriteLine("  Ok: " + r.Ok);
            Console.WriteLine("  State: " + r.State);
            if (!string.IsNullOrEmpty(r.DisplayName))
            {
                Console.WriteLine("  DisplayName: " + r.DisplayName);
            }
            if (!string.IsNullOrEmpty(r.KioskAccount))
            {
                Console.WriteLine("  KioskAccount: " + r.KioskAccount);
            }
            if (!string.IsNullOrEmpty(r.KioskSid))
            {
                Console.WriteLine("  KioskSid: " + r.KioskSid);
            }
            if (!string.IsNullOrEmpty(r.ResolvedFrom))
            {
                Console.WriteLine("  ResolvedFrom: " + r.ResolvedFrom);
            }
            if (r.AlreadyEmpty)
            {
                Console.WriteLine("  AlreadyEmpty: True");
            }
            if (r.OutcomeIndeterminate)
            {
                Console.WriteLine("  OutcomeIndeterminate: True");
            }
            if (!string.IsNullOrEmpty(r.LegacyKioskModeApp))
            {
                Console.WriteLine("  LegacyKioskModeApp: " + r.LegacyKioskModeApp);
            }
            if (!string.IsNullOrEmpty(r.Diagnostics))
            {
                Console.WriteLine("  Diagnostics: " + r.Diagnostics);
            }
            if (!string.IsNullOrEmpty(r.Error))
            {
                Console.WriteLine("  Error: " + r.Error);
            }
            Console.WriteLine("  CleanupSucceeded: " + r.CleanupSucceeded);
            if (!string.IsNullOrEmpty(r.CleanupError))
            {
                Console.WriteLine("  CleanupError: " + r.CleanupError);
            }
        }

        private static void PrintPolicySnapshot(EdgePolicySnapshot snap)
        {
            Console.WriteLine("  GpoDisplayName: " + (snap.GpoDisplayName ?? "<none>"));
            Console.WriteLine("  GpoUserFileSysPath: " + (snap.GpoUserFileSysPath ?? "<none>"));
            Console.WriteLine("  KioskAddressBarEditingEnabled: " +
                (snap.HasKioskAddressBarEditingEnabled ? snap.KioskAddressBarEditingEnabled.ToString() : "<not set>"));

            Console.WriteLine("  URLBlocklist (" + snap.UrlBlocklist.Count + "):");
            for (int i = 0; i < snap.UrlBlocklist.Count; i++)
            {
                Console.WriteLine("    " + snap.UrlBlocklist[i].Key + " = " + snap.UrlBlocklist[i].Value);
            }

            Console.WriteLine("  URLAllowlist (" + snap.UrlAllowlist.Count + "):");
            for (int i = 0; i < snap.UrlAllowlist.Count; i++)
            {
                Console.WriteLine("    " + snap.UrlAllowlist[i].Key + " = " + snap.UrlAllowlist[i].Value);
            }

            Console.WriteLine("  HasOtherPolicies: " + snap.HasOtherPolicies + " (Count=" + snap.OtherPolicyPaths.Count + ")");
        }

        private static bool IsHelpArg(string arg)
        {
            return string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(arg, "/?", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string GetOptionValue(string[] args, string option)
        {
            for (int i = 1; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], option, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return null;
        }

        private static string RequireOptionValue(string[] args, string option)
        {
            string val = GetOptionValue(args, option);
            if (string.IsNullOrWhiteSpace(val))
            {
                throw new ArgumentException("Missing required option: " + option);
            }
            return val;
        }

        internal static string VerifyAppliedPolicies(EdgePolicySnapshot snap, IList<string> expectedAllowlist)
        {
            if (snap == null)
            {
                return "Policy snapshot is null.";
            }
            if (!snap.HasKioskAddressBarEditingEnabled || snap.KioskAddressBarEditingEnabled != 0)
            {
                return "Expected KioskAddressBarEditingEnabled=0, got " +
                    (snap.HasKioskAddressBarEditingEnabled ? snap.KioskAddressBarEditingEnabled.ToString() : "<not set>");
            }
            if (snap.UrlBlocklist.Count != 1 ||
                snap.UrlBlocklist[0].Key != "1" ||
                snap.UrlBlocklist[0].Value != "*")
            {
                return "Expected URLBlocklist { 1 = * }, got count=" + snap.UrlBlocklist.Count;
            }

            List<string> expected = KioskEdgePolicy.NormalizeAndValidateAllowlist(expectedAllowlist);
            if (snap.UrlAllowlist.Count != expected.Count)
            {
                return string.Format("Expected URLAllowlist count={0}, got {1}.", expected.Count, snap.UrlAllowlist.Count);
            }
            for (int i = 0; i < expected.Count; i++)
            {
                string expectedKey = (i + 1).ToString();
                if (snap.UrlAllowlist[i].Key != expectedKey ||
                    !string.Equals(snap.UrlAllowlist[i].Value, expected[i], StringComparison.Ordinal))
                {
                    return string.Format(
                        "URLAllowlist mismatch at index {0}: expected ({1}={2}), got ({3}={4}).",
                        i, expectedKey, expected[i], snap.UrlAllowlist[i].Key, snap.UrlAllowlist[i].Value);
                }
            }
            return null;
        }

        internal static string VerifyRemovedPolicies(EdgePolicySnapshot snap)
        {
            if (snap == null)
            {
                return "Policy snapshot is null.";
            }
            if (snap.HasKioskAddressBarEditingEnabled)
            {
                return "KioskAddressBarEditingEnabled still exists after removal.";
            }
            if (snap.UrlBlocklist.Count != 0)
            {
                return "URLBlocklist still has " + snap.UrlBlocklist.Count + " entries after removal.";
            }
            if (snap.UrlAllowlist.Count != 0)
            {
                return "URLAllowlist still has " + snap.UrlAllowlist.Count + " entries after removal.";
            }
            return null;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("KioskSetup V1 (net48, x64) — launch with no args for WinForms UI");
            Console.WriteLine();
            Console.WriteLine("CLI Commands (diagnostics and emergency removal only):");
            Console.WriteLine("  --help");
            Console.WriteLine("  status [--sid <SID>] [--dir <path>]");
            Console.WriteLine("  gpo-read --sid <SID>");
            Console.WriteLine("  remove [--sid <SID>] [--dir <path>] [--remove-files]");
        }
    }
}

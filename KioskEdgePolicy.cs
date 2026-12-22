using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace KioskSetup
{
    public sealed class EdgePolicySnapshot
    {
        public string UserSid { get; set; }
        public string GpoDisplayName { get; set; }
        public string GpoUserFileSysPath { get; set; }
        public bool HasKioskAddressBarEditingEnabled { get; set; }
        public int? KioskAddressBarEditingEnabled { get; set; }
        public List<KeyValuePair<string, string>> UrlBlocklist { get; set; }
        public List<KeyValuePair<string, string>> UrlAllowlist { get; set; }
        public bool HasOtherPolicies { get; set; }
        public List<string> OtherPolicyPaths { get; set; }

        public EdgePolicySnapshot()
        {
            UrlBlocklist = new List<KeyValuePair<string, string>>();
            UrlAllowlist = new List<KeyValuePair<string, string>>();
            OtherPolicyPaths = new List<string>();
        }
    }

    public sealed class EdgePolicyRemoveResult
    {
        public bool RemovedAddressBarPolicy { get; set; }
        public bool RemovedBlocklist { get; set; }
        public bool RemovedAllowlist { get; set; }
        public bool SavedWithAddFlag { get; set; }
        public bool HasOtherPoliciesRemaining { get; set; }
    }

    public sealed class GpUpdateResult
    {
        public int ExitCode { get; set; }
        public string StandardOutput { get; set; }
        public string StandardError { get; set; }
    }

    public enum MachineUrlBlocklistState
    {
        NotExists,
        Empty,
        HasRules
    }

    public sealed class MachineUrlBlocklistCheckResult
    {
        public MachineUrlBlocklistState State { get; set; }
        public string KeyPath { get; set; }
        public int ValueCount { get; set; }
        public int SubKeyCount { get; set; }
        public List<KeyValuePair<string, string>> Values { get; set; }
        public List<string> SubKeyNames { get; set; }

        public MachineUrlBlocklistCheckResult()
        {
            Values = new List<KeyValuePair<string, string>>();
            SubKeyNames = new List<string>();
        }
    }

    /// <summary>
    /// Native IGroupPolicyObject2 COM wrapper for per-user Local GPO Edge policies.
    /// GUIDs, flags, and vtable slots verified against Windows SDK 10.0.26100.0 GPEdit.h
    /// and Windows 11 System32\gpedit.dll MIDL proxy/stub metadata.
    /// </summary>
    public static class KioskEdgePolicy
    {
        // GPEdit.h line 83
        private static readonly Guid ClsidGroupPolicyObject = new Guid("EA502722-A23D-11D1-A7D3-0000F87571E3");
        // HKCR\Interface & Microsoft Learn (IGroupPolicyObject2)
        private static readonly Guid IidGroupPolicyObject2 = new Guid("7E37D5E7-263D-45CF-842B-96A95C63E46C");
        // GPEdit.h line 98
        private static readonly Guid RegistryExtensionGuid = new Guid("35378EAC-683F-11D2-A89A-00C04FBBCFA2");
        // GPEdit.h line 31
        private static readonly Guid ClsidGpeSnapIn = new Guid("8FC0B734-A0E1-11D1-A7D3-0000F87571E3");

        private const uint GPO_SECTION_USER = 1;           // GPEdit.h line 195
        private const uint GPO_OPEN_LOAD_REGISTRY = 0x01;  // GPEdit.h line 372
        private const uint GPO_OPEN_READ_ONLY = 0x02;      // GPEdit.h line 373

        private const string EdgePolicyKeyPath = @"Software\Policies\Microsoft\Edge";
        private const string UrlBlocklistSubKeyName = "URLBlocklist";
        private const string UrlAllowlistSubKeyName = "URLAllowlist";
        private const string AddressBarValueName = "KioskAddressBarEditingEnabled";

        public const int MaxUrlListEntries = 1000;
        public const string MachineUrlBlocklistKeyPath = @"SOFTWARE\Policies\Microsoft\Edge\URLBlocklist";

        public static MachineUrlBlocklistCheckResult CheckMachineUrlBlocklist()
        {
            using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                return CheckUrlBlocklistInKey(hklm, MachineUrlBlocklistKeyPath);
            }
        }

        internal static MachineUrlBlocklistCheckResult CheckUrlBlocklistInKey(RegistryKey baseKey, string subKeyPath)
        {
            MachineUrlBlocklistCheckResult result = new MachineUrlBlocklistCheckResult();
            result.KeyPath = subKeyPath;

            using (RegistryKey key = baseKey.OpenSubKey(subKeyPath, false))
            {
                if (key == null)
                {
                    result.State = MachineUrlBlocklistState.NotExists;
                    return result;
                }

                string[] valueNames = key.GetValueNames();
                string[] subKeyNames = key.GetSubKeyNames();
                result.ValueCount = valueNames.Length;
                result.SubKeyCount = subKeyNames.Length;

                Array.Sort(valueNames, ComparePolicyValueNames);
                for (int i = 0; i < valueNames.Length; i++)
                {
                    object val = key.GetValue(valueNames[i], null);
                    result.Values.Add(new KeyValuePair<string, string>(
                        valueNames[i],
                        val == null ? string.Empty : val.ToString()));
                }
                for (int i = 0; i < subKeyNames.Length; i++)
                {
                    result.SubKeyNames.Add(subKeyNames[i]);
                }

                result.State = (valueNames.Length == 0 && subKeyNames.Length == 0)
                    ? MachineUrlBlocklistState.Empty
                    : MachineUrlBlocklistState.HasRules;
                return result;
            }
        }

        public static bool DeleteEmptyMachineUrlBlocklist()
        {
            using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                return DeleteEmptyUrlBlocklistInKey(hklm, MachineUrlBlocklistKeyPath);
            }
        }

        internal static bool DeleteEmptyUrlBlocklistInKey(RegistryKey baseKey, string subKeyPath)
        {
            MachineUrlBlocklistCheckResult check = CheckUrlBlocklistInKey(baseKey, subKeyPath);
            if (check.State == MachineUrlBlocklistState.NotExists)
            {
                return false;
            }
            if (check.State == MachineUrlBlocklistState.HasRules)
            {
                throw new InvalidOperationException(
                    "Refusing to delete URLBlocklist because it contains values or subkeys.");
            }

            // Re-open non-recursively; DeleteSubKey throws if subkeys exist.
            baseKey.DeleteSubKey(subKeyPath, false);
            return true;
        }

        /// <summary>
        /// Flattened vtable matching IUnknown (0..2), IGroupPolicyObject (3..20),
        /// and IGroupPolicyObject2 (21..22) verified against Windows 11 gpedit.dll.
        /// Slot 21: OpenLocalMachineGPOForPrincipal (stackSize=0x20, 2 args)
        /// Slot 22: GetRegistryKeyPath (stackSize=0x28, 3 args)
        /// </summary>
        [ComImport]
        [Guid("7E37D5E7-263D-45CF-842B-96A95C63E46C")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IGroupPolicyObject2
        {
            // Slot 3
            [PreserveSig]
            int New(
                [MarshalAs(UnmanagedType.LPWStr)] string pszDomainName,
                [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName,
                uint dwFlags);

            // Slot 4
            [PreserveSig]
            int OpenDSGPO(
                [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
                uint dwFlags);

            // Slot 5
            [PreserveSig]
            int OpenLocalMachineGPO(uint dwFlags);

            // Slot 6
            [PreserveSig]
            int OpenRemoteMachineGPO(
                [MarshalAs(UnmanagedType.LPWStr)] string pszComputerName,
                uint dwFlags);

            // Slot 7
            [PreserveSig]
            int Save(
                [MarshalAs(UnmanagedType.Bool)] bool bMachine,
                [MarshalAs(UnmanagedType.Bool)] bool bAdd,
                ref Guid pGuidExtension,
                ref Guid pGuid);

            // Slot 8
            [PreserveSig]
            int Delete();

            // Slot 9
            [PreserveSig]
            int GetName(
                [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName,
                int cchMaxLength);

            // Slot 10
            [PreserveSig]
            int GetDisplayName(
                [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName,
                int cchMaxLength);

            // Slot 11
            [PreserveSig]
            int SetDisplayName(
                [MarshalAs(UnmanagedType.LPWStr)] string pszName);

            // Slot 12
            [PreserveSig]
            int GetPath(
                [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszPath,
                int cchMaxLength);

            // Slot 13
            [PreserveSig]
            int GetDSPath(
                uint dwSection,
                [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszPath,
                int cchMaxPath);

            // Slot 14
            [PreserveSig]
            int GetFileSysPath(
                uint dwSection,
                [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszPath,
                int cchMaxPath);

            // Slot 15
            [PreserveSig]
            int GetRegistryKey(
                uint dwSection,
                out IntPtr hKey);

            // Slot 16
            [PreserveSig]
            int GetOptions(out uint dwOptions);

            // Slot 17
            [PreserveSig]
            int SetOptions(uint dwOptions, uint dwMask);

            // Slot 18
            [PreserveSig]
            int GetType(out uint gpoType);

            // Slot 19
            [PreserveSig]
            int GetMachineName(
                [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName,
                int cchMaxLength);

            // Slot 20
            [PreserveSig]
            int GetPropertySheetPages(
                out IntPtr hPages,
                out uint uPageCount);

            // Slot 21 (IGroupPolicyObject2)
            [PreserveSig]
            int OpenLocalMachineGPOForPrincipal(
                [MarshalAs(UnmanagedType.LPWStr)] string pszLocalUserOrGroupSID,
                uint dwFlags);

            // Slot 22 (IGroupPolicyObject2)
            [PreserveSig]
            int GetRegistryKeyPath(
                uint dwSection,
                [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszRegistryKeyPath,
                int cchMaxLength);
        }

        public static void ApplyPolicies(string userSid, string requiredLocalRule, IList<string> externalAllowlist)
        {
            ValidateSid(userSid);
            List<string> cleaned = NormalizeAndValidateAllowlist(requiredLocalRule, externalAllowlist);

            RunOnSta(delegate
            {
                IGroupPolicyObject2 gpo = CreateGpoInstance();
                try
                {
                    int hr = gpo.OpenLocalMachineGPOForPrincipal(userSid, GPO_OPEN_LOAD_REGISTRY);
                    ThrowIfFailed("OpenLocalMachineGPOForPrincipal", hr);

                    IntPtr hKey;
                    hr = gpo.GetRegistryKey(GPO_SECTION_USER, out hKey);
                    ThrowIfFailed("GetRegistryKey(GPO_SECTION_USER)", hr);

                    if (hKey == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("GetRegistryKey returned a null handle.");
                    }

                    using (SafeRegistryHandle safeHandle = new SafeRegistryHandle(hKey, true))
                    using (RegistryKey userRoot = RegistryKey.FromHandle(safeHandle))
                    {
                        using (RegistryKey edgeKey = userRoot.CreateSubKey(EdgePolicyKeyPath))
                        {
                            if (edgeKey == null)
                            {
                                throw new InvalidOperationException("Failed to create/open key: " + EdgePolicyKeyPath);
                            }

                            edgeKey.SetValue(AddressBarValueName, 0, RegistryValueKind.DWord);

                            ReplaceStringList(edgeKey, UrlBlocklistSubKeyName, new string[] { "*" });
                            ReplaceStringList(edgeKey, UrlAllowlistSubKeyName, cleaned);
                        }
                    }

                    Guid extGuid = RegistryExtensionGuid;
                    Guid snapInGuid = ClsidGpeSnapIn;
                    hr = gpo.Save(false, true, ref extGuid, ref snapInGuid);
                    ThrowIfFailed("Save(bMachine=false, bAdd=true)", hr);
                }
                finally
                {
                    ReleaseComObjectSafe(gpo);
                }

                return true;
            });
        }

        public static EdgePolicySnapshot ReadPolicies(string userSid)
        {
            ValidateSid(userSid);

            return RunOnSta(delegate
            {
                EdgePolicySnapshot snapshot = new EdgePolicySnapshot();
                snapshot.UserSid = userSid;

                IGroupPolicyObject2 gpo = CreateGpoInstance();
                try
                {
                    int hr = gpo.OpenLocalMachineGPOForPrincipal(
                        userSid,
                        GPO_OPEN_LOAD_REGISTRY | GPO_OPEN_READ_ONLY);
                    ThrowIfFailed("OpenLocalMachineGPOForPrincipal(READ_ONLY)", hr);

                    StringBuilder nameBuf = new StringBuilder(512);
                    if (gpo.GetDisplayName(nameBuf, nameBuf.Capacity) >= 0)
                    {
                        snapshot.GpoDisplayName = nameBuf.ToString();
                    }

                    StringBuilder pathBuf = new StringBuilder(1024);
                    if (gpo.GetFileSysPath(GPO_SECTION_USER, pathBuf, pathBuf.Capacity) >= 0)
                    {
                        snapshot.GpoUserFileSysPath = pathBuf.ToString();
                    }

                    IntPtr hKey;
                    hr = gpo.GetRegistryKey(GPO_SECTION_USER, out hKey);
                    ThrowIfFailed("GetRegistryKey(GPO_SECTION_USER)", hr);

                    if (hKey == IntPtr.Zero)
                    {
                        return snapshot;
                    }

                    using (SafeRegistryHandle safeHandle = new SafeRegistryHandle(hKey, true))
                    using (RegistryKey userRoot = RegistryKey.FromHandle(safeHandle))
                    {
                        using (RegistryKey edgeKey = userRoot.OpenSubKey(EdgePolicyKeyPath, false))
                        {
                            if (edgeKey != null)
                            {
                                object addrVal = edgeKey.GetValue(AddressBarValueName, null);
                                if (addrVal != null)
                                {
                                    snapshot.HasKioskAddressBarEditingEnabled = true;
                                    snapshot.KioskAddressBarEditingEnabled = Convert.ToInt32(addrVal);
                                }

                                ReadStringList(edgeKey, UrlBlocklistSubKeyName, snapshot.UrlBlocklist);
                                ReadStringList(edgeKey, UrlAllowlistSubKeyName, snapshot.UrlAllowlist);
                            }
                        }

                        CollectOtherPolicyPaths(userRoot, string.Empty, snapshot.OtherPolicyPaths);
                        snapshot.HasOtherPolicies = snapshot.OtherPolicyPaths.Count > 0;
                    }
                }
                finally
                {
                    ReleaseComObjectSafe(gpo);
                }

                return snapshot;
            });
        }

        public static EdgePolicyRemoveResult RemovePolicies(string userSid)
        {
            ValidateSid(userSid);

            return RunOnSta(delegate
            {
                EdgePolicyRemoveResult result = new EdgePolicyRemoveResult();

                IGroupPolicyObject2 gpo = CreateGpoInstance();
                try
                {
                    int hr = gpo.OpenLocalMachineGPOForPrincipal(userSid, GPO_OPEN_LOAD_REGISTRY);
                    ThrowIfFailed("OpenLocalMachineGPOForPrincipal", hr);

                    IntPtr hKey;
                    hr = gpo.GetRegistryKey(GPO_SECTION_USER, out hKey);
                    ThrowIfFailed("GetRegistryKey(GPO_SECTION_USER)", hr);

                    if (hKey == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("GetRegistryKey returned a null handle.");
                    }

                    bool hasOtherPolicies;
                    using (SafeRegistryHandle safeHandle = new SafeRegistryHandle(hKey, true))
                    using (RegistryKey userRoot = RegistryKey.FromHandle(safeHandle))
                    {
                        using (RegistryKey edgeKey = userRoot.OpenSubKey(EdgePolicyKeyPath, true))
                        {
                            if (edgeKey != null)
                            {
                                if (ValueExists(edgeKey, AddressBarValueName))
                                {
                                    edgeKey.DeleteValue(AddressBarValueName, false);
                                    result.RemovedAddressBarPolicy = true;
                                }

                                if (SubKeyExists(edgeKey, UrlBlocklistSubKeyName))
                                {
                                    edgeKey.DeleteSubKeyTree(UrlBlocklistSubKeyName, false);
                                    result.RemovedBlocklist = true;
                                }

                                if (SubKeyExists(edgeKey, UrlAllowlistSubKeyName))
                                {
                                    edgeKey.DeleteSubKeyTree(UrlAllowlistSubKeyName, false);
                                    result.RemovedAllowlist = true;
                                }
                            }
                        }

                        // Remove parent keys only if completely empty.
                        DeleteKeyIfEmpty(userRoot, EdgePolicyKeyPath);
                        DeleteKeyIfEmpty(userRoot, @"Software\Policies\Microsoft");
                        DeleteKeyIfEmpty(userRoot, @"Software\Policies");
                        DeleteKeyIfEmpty(userRoot, @"Software");

                        hasOtherPolicies = HasAnyValueOrSubKey(userRoot);
                    }

                    result.HasOtherPoliciesRemaining = hasOtherPolicies;
                    result.SavedWithAddFlag = hasOtherPolicies;

                    Guid extGuid = RegistryExtensionGuid;
                    Guid snapInGuid = ClsidGpeSnapIn;
                    hr = gpo.Save(false, hasOtherPolicies, ref extGuid, ref snapInGuid);
                    ThrowIfFailed(
                        string.Format("Save(bMachine=false, bAdd={0})", hasOtherPolicies),
                        hr);
                }
                finally
                {
                    ReleaseComObjectSafe(gpo);
                }

                return result;
            });
        }

        public static GpUpdateResult RunGpUpdate()
        {
            string gpUpdateExe = Path.Combine(Environment.SystemDirectory, "gpupdate.exe");
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = gpUpdateExe;
            psi.Arguments = "/force";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            using (Process p = Process.Start(psi))
            {
                if (p == null)
                {
                    throw new InvalidOperationException("Failed to start " + gpUpdateExe);
                }

                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();

                GpUpdateResult r = new GpUpdateResult();
                r.ExitCode = p.ExitCode;
                r.StandardOutput = stdout;
                r.StandardError = stderr;
                return r;
            }
        }

        private static IGroupPolicyObject2 CreateGpoInstance()
        {
            Type comType = Type.GetTypeFromCLSID(ClsidGroupPolicyObject, true);
            object obj = Activator.CreateInstance(comType);
            IGroupPolicyObject2 gpo = obj as IGroupPolicyObject2;
            if (gpo == null)
            {
                ReleaseComObjectSafe(obj);
                throw new InvalidCastException(
                    "Created CLSID_GroupPolicyObject does not support IGroupPolicyObject2 (" +
                    IidGroupPolicyObject2.ToString("B") + ").");
            }

            return gpo;
        }

        private static void ReplaceStringList(RegistryKey edgeKey, string subKeyName, IList<string> values)
        {
            using (RegistryKey listKey = edgeKey.CreateSubKey(subKeyName))
            {
                if (listKey == null)
                {
                    throw new InvalidOperationException("Failed to create/open key: " + EdgePolicyKeyPath + "\\" + subKeyName);
                }

                string[] existingNames = listKey.GetValueNames();
                for (int i = 0; i < existingNames.Length; i++)
                {
                    listKey.DeleteValue(existingNames[i], false);
                }

                for (int i = 0; i < values.Count; i++)
                {
                    string name = (i + 1).ToString();
                    listKey.SetValue(name, values[i], RegistryValueKind.String);
                }
            }
        }

        private static void ReadStringList(RegistryKey edgeKey, string subKeyName, List<KeyValuePair<string, string>> target)
        {
            using (RegistryKey listKey = edgeKey.OpenSubKey(subKeyName, false))
            {
                if (listKey == null)
                {
                    return;
                }

                string[] names = listKey.GetValueNames();
                Array.Sort(names, ComparePolicyValueNames);
                for (int i = 0; i < names.Length; i++)
                {
                    object val = listKey.GetValue(names[i], null);
                    target.Add(new KeyValuePair<string, string>(names[i], val == null ? string.Empty : val.ToString()));
                }
            }
        }

        private static int ComparePolicyValueNames(string a, string b)
        {
            int ia;
            int ib;
            if (int.TryParse(a, out ia) && int.TryParse(b, out ib))
            {
                return ia.CompareTo(ib);
            }
            return string.CompareOrdinal(a, b);
        }

        private static void CollectOtherPolicyPaths(RegistryKey key, string relativePath, List<string> results)
        {
            string[] valueNames = key.GetValueNames();
            for (int i = 0; i < valueNames.Length; i++)
            {
                string vn = valueNames[i];
                if (string.Equals(relativePath, EdgePolicyKeyPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(vn, AddressBarValueName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add(string.IsNullOrEmpty(relativePath) ? vn : (relativePath + "\\" + vn));
            }

            string[] subKeys = key.GetSubKeyNames();
            for (int i = 0; i < subKeys.Length; i++)
            {
                string subName = subKeys[i];
                string childRel = string.IsNullOrEmpty(relativePath) ? subName : (relativePath + "\\" + subName);

                if (string.Equals(childRel, EdgePolicyKeyPath + "\\" + UrlBlocklistSubKeyName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(childRel, EdgePolicyKeyPath + "\\" + UrlAllowlistSubKeyName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using (RegistryKey child = key.OpenSubKey(subName, false))
                {
                    if (child != null)
                    {
                        CollectOtherPolicyPaths(child, childRel, results);
                    }
                }
            }
        }

        private static bool ValueExists(RegistryKey key, string name)
        {
            string[] names = key.GetValueNames();
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool SubKeyExists(RegistryKey key, string name)
        {
            string[] names = key.GetSubKeyNames();
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void DeleteKeyIfEmpty(RegistryKey root, string subKeyPath)
        {
            bool canDelete = false;
            using (RegistryKey k = root.OpenSubKey(subKeyPath, false))
            {
                if (k == null)
                {
                    return;
                }
                canDelete = k.ValueCount == 0 && k.SubKeyCount == 0;
            }

            if (canDelete)
            {
                root.DeleteSubKey(subKeyPath, false);
            }
        }

        private static bool HasAnyValueOrSubKey(RegistryKey root)
        {
            return root.ValueCount > 0 || root.SubKeyCount > 0;
        }

        internal static List<string> NormalizeAndValidateAllowlist(string requiredLocalRule, IList<string> externalAllowlist)
        {
            string reqErr;
            if (!WhitelistManager.TryValidateRequiredLocalRule(requiredLocalRule, out reqErr))
            {
                throw new ArgumentException("Invalid required local allowlist rule: " + (reqErr ?? "missing"), "requiredLocalRule");
            }

            string trimmedRequired = requiredLocalRule.Trim();
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            seen.Add(trimmedRequired);
            result.Add(trimmedRequired);

            if (externalAllowlist != null)
            {
                for (int i = 0; i < externalAllowlist.Count; i++)
                {
                    string raw = externalAllowlist[i];
                    if (raw == null)
                    {
                        throw new ArgumentException("Invalid external allowlist rule: 規則不可為 null。", "externalAllowlist");
                    }

                    string trimmed = raw.Trim();
                    if (trimmed.Length == 0)
                    {
                        throw new ArgumentException("Invalid external allowlist rule: 規則不可為空白。", "externalAllowlist");
                    }

                    string syntaxErr;
                    if (!WhitelistManager.TryValidateExternalRule(trimmed, out syntaxErr))
                    {
                        throw new ArgumentException("Invalid external allowlist rule: " + syntaxErr, "externalAllowlist");
                    }

                    if (seen.Add(trimmed))
                    {
                        result.Add(trimmed);
                    }
                }
            }

            if (result.Count > MaxUrlListEntries)
            {
                throw new ArgumentException(
                    string.Format("Allowlist has {0} entries, exceeding Microsoft Edge limit of {1}.",
                        result.Count, MaxUrlListEntries),
                    "externalAllowlist");
            }

            return result;
        }

        private static void ValidateSid(string userSid)
        {
            if (string.IsNullOrWhiteSpace(userSid))
            {
                throw new ArgumentException("Target user SID is required.", "userSid");
            }

            // Throws ArgumentException if malformed.
            new SecurityIdentifier(userSid.Trim());
        }

        private static void ThrowIfFailed(string operation, int hr)
        {
            if (hr < 0)
            {
                throw new COMException(
                    string.Format("{0} failed with HRESULT 0x{1:X8}.", operation, hr),
                    hr);
            }
        }

        private static void ReleaseComObjectSafe(object comObject)
        {
            if (comObject != null && Marshal.IsComObject(comObject))
            {
                Marshal.FinalReleaseComObject(comObject);
            }
        }

        private static T RunOnSta<T>(Func<T> action)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                return action();
            }

            T result = default(T);
            Exception captured = null;

            Thread staThread = new Thread((ThreadStart)delegate
            {
                try
                {
                    result = action();
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
            });
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();

            if (captured != null)
            {
                throw new InvalidOperationException(captured.Message, captured);
            }

            return result;
        }
    }
}

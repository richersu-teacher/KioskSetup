using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using Microsoft.Win32;

namespace KioskSetup
{
    public enum AssignedAccessState
    {
        None,
        ManagedByKioskSetup,
        ExternalKiosk
    }

    public sealed class WindowsVersionInfo
    {
        public Version OsVersion { get; set; }
        public int BuildNumber { get; set; }
        public string ProductName { get; set; }
        public string EditionId { get; set; }
        public string DisplayVersion { get; set; }
        public string DisplayName { get; set; }
        public bool IsSupported { get; set; }
        public string SupportNote { get; set; }

        public string FormatSummary()
        {
            string verPart = string.IsNullOrWhiteSpace(DisplayVersion) ? string.Empty : (" " + DisplayVersion);
            return string.Format("{0}{1} (Build {2})", DisplayName, verPart, BuildNumber);
        }
    }

    public sealed class KioskAccessResult
    {
        public bool Ok { get; set; }
        public AssignedAccessState State { get; set; }
        public string Error { get; set; }
        public string ConfigurationXml { get; set; }
        public string LegacyKioskModeApp { get; set; }
        public string DisplayName { get; set; }
        public string KioskAccount { get; set; }
        public string KioskSid { get; set; }
        public string ResolvedFrom { get; set; }
        public string Diagnostics { get; set; }
        public bool AlreadyEmpty { get; set; }
        public bool OutcomeIndeterminate { get; set; }
        public bool CleanupSucceeded { get; set; }
        public string CleanupError { get; set; }
    }

    /// <summary>
    /// Windows Assigned Access configuration via Configuration CSP / MDM_AssignedAccess WMI Bridge
    /// executed through a one-shot LocalSystem Scheduled Task.
    /// </summary>
    public static class KioskAccess
    {
        public const string ProfileId = "{8F4B2C10-6D3E-4A91-9E27-3C5B7A1D0E42}";
        public const string DefaultDisplayName = "LibraryKiosk";
        public const string DefaultKioskFolderName = "Kiosk";
        public const string WebsiteDirectoryName = "website";
        public const int DefaultIdleTimeoutMinutes = 15;
        public const int DefaultEdgeScalePercent = 0; // 0 = follow system

        private const string NsDefault = "http://schemas.microsoft.com/AssignedAccess/2017/config";
        private const string NsRs5 = "http://schemas.microsoft.com/AssignedAccess/201810/config";
        private const string NsV3 = "http://schemas.microsoft.com/AssignedAccess/2020/config";
        private const string NsV4 = "http://schemas.microsoft.com/AssignedAccess/2021/config";

        private const string SystemTaskTimeoutSeconds = "60";

        public static string GetSystemDriveRoot()
        {
            return Path.GetPathRoot(Environment.SystemDirectory);
        }

        public static string GetDefaultKioskDirectory()
        {
            return Path.Combine(GetSystemDriveRoot(), DefaultKioskFolderName);
        }

        public static string GetWebsiteDirectory(string kioskDirectory)
        {
            return Path.Combine(Path.GetFullPath(kioskDirectory), WebsiteDirectoryName);
        }

        public static string GetHomepageFilePath(string kioskDirectory)
        {
            return Path.Combine(GetWebsiteDirectory(kioskDirectory), "index.html");
        }

        public static string GetHomepageFilePath(string kioskDirectory, string homepageMode)
        {
            return GetHomepageFilePath(kioskDirectory);
        }

        public static string GetHomepageFileUri(string kioskDirectory)
        {
            string indexPath = GetHomepageFilePath(kioskDirectory);
            return new Uri(indexPath).AbsoluteUri;
        }

        public static string GetHomepageFileUri(string kioskDirectory, string homepageMode)
        {
            return GetHomepageFileUri(kioskDirectory);
        }

        public static string GetWebsiteDirectoryUri(string kioskDirectory)
        {
            string websiteDir = GetWebsiteDirectory(kioskDirectory);
            if (!websiteDir.EndsWith("\\", StringComparison.Ordinal) &&
                !websiteDir.EndsWith("/", StringComparison.Ordinal))
            {
                websiteDir += Path.DirectorySeparatorChar;
            }
            string uri = new Uri(websiteDir).AbsoluteUri;
            if (!uri.EndsWith("/", StringComparison.Ordinal))
            {
                uri += "/";
            }
            return uri;
        }

        public static string GetRequiredAllowlistRule(string kioskDirectory, string homepageMode)
        {
            string normalizedMode;
            if (!KioskSettings.TryParseHomepageMode(homepageMode, out normalizedMode))
            {
                throw new ArgumentException("無效的首頁模式：" + (homepageMode ?? "<null>"), "homepageMode");
            }
            if (string.Equals(normalizedMode, KioskSettings.ModeWebsiteDirectory, StringComparison.Ordinal))
            {
                return GetWebsiteDirectoryUri(kioskDirectory);
            }
            return GetHomepageFileUri(kioskDirectory);
        }

        public static bool IsOfficialUnifiedStartUri(string kioskDirectory, string startUri)
        {
            if (string.IsNullOrWhiteSpace(startUri))
            {
                return false;
            }
            string effectiveDir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? GetDefaultKioskDirectory()
                : kioskDirectory;
            return AreStartupUrisEquivalent(startUri, GetHomepageFileUri(effectiveDir));
        }

        public static string DeriveRequiredAllowlistRuleForStartUri(
            string kioskDirectory,
            string startUri,
            string persistedHomepageMode)
        {
            if (!IsOfficialUnifiedStartUri(kioskDirectory, startUri))
            {
                return null;
            }

            string normalizedMode;
            if (!KioskSettings.TryParseHomepageMode(persistedHomepageMode, out normalizedMode))
            {
                return null;
            }

            string effectiveDir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? GetDefaultKioskDirectory()
                : kioskDirectory;
            return GetRequiredAllowlistRule(effectiveDir, normalizedMode);
        }

        public static bool AreStartupUrisEquivalent(string uriA, string uriB)
        {
            if (string.IsNullOrWhiteSpace(uriA) || string.IsNullOrWhiteSpace(uriB))
            {
                return false;
            }

            string a = uriA.Trim();
            string b = uriB.Trim();

            Uri parsedA;
            Uri parsedB;
            if (Uri.TryCreate(a, UriKind.Absolute, out parsedA) &&
                Uri.TryCreate(b, UriKind.Absolute, out parsedB))
            {
                if (parsedA.IsFile && parsedB.IsFile)
                {
                    try
                    {
                        string pathA = Path.GetFullPath(parsedA.LocalPath);
                        string pathB = Path.GetFullPath(parsedB.LocalPath);
                        return string.Equals(pathA, pathB, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        // Fall through to AbsoluteUri comparison.
                    }
                }
                return string.Equals(parsedA.AbsoluteUri, parsedB.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
            }

            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsAdministrator()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        public static string FindEdgeExecutablePath()
        {
            List<string> candidates = new List<string>();

            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            if (!string.IsNullOrEmpty(pf86))
            {
                candidates.Add(Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"));
            }

            string pf = Environment.GetEnvironmentVariable("ProgramW6432");
            if (string.IsNullOrEmpty(pf))
            {
                pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            }
            if (!string.IsNullOrEmpty(pf))
            {
                candidates.Add(Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    return candidates[i];
                }
            }

            string fromReg = TryGetEdgePathFromAppPaths(RegistryView.Registry64);
            if (!string.IsNullOrEmpty(fromReg) && File.Exists(fromReg))
            {
                return fromReg;
            }

            fromReg = TryGetEdgePathFromAppPaths(RegistryView.Registry32);
            if (!string.IsNullOrEmpty(fromReg) && File.Exists(fromReg))
            {
                return fromReg;
            }

            return null;
        }

        private static string TryGetEdgePathFromAppPaths(RegistryView view)
        {
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (RegistryKey key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue(null, null);
                        if (val != null)
                        {
                            return val.ToString();
                        }
                    }
                }
            }
            catch
            {
                // Ignore inaccessible registry view.
            }
            return null;
        }

        public static bool IsSupportedScalePercent(int scalePercent)
        {
            return scalePercent == 0 ||
                   scalePercent == 100 ||
                   scalePercent == 125 ||
                   scalePercent == 150;
        }

        public static string FormatScaleFactorArgValue(int scalePercent)
        {
            switch (scalePercent)
            {
                case 0:
                    return null;
                case 100:
                    return "1";
                case 125:
                    return "1.25";
                case 150:
                    return "1.5";
                default:
                    throw new ArgumentOutOfRangeException(
                        "scalePercent",
                        "Unsupported Edge scale percent (allowed: 0, 100, 125, 150): " + scalePercent);
            }
        }

        public static string BuildEdgeArguments(string startUrl, int idleTimeoutMinutes, int edgeScalePercent)
        {
            if (string.IsNullOrWhiteSpace(startUrl))
            {
                throw new ArgumentException("Start URL is required.", "startUrl");
            }
            if (idleTimeoutMinutes < 0 || idleTimeoutMinutes > 1440)
            {
                throw new ArgumentOutOfRangeException("idleTimeoutMinutes", "Must be between 0 and 1440.");
            }

            string scaleArg = FormatScaleFactorArgValue(edgeScalePercent);
            string quotedStartUrl = startUrl.IndexOf(' ') >= 0
                ? "\"" + startUrl + "\""
                : startUrl;

            string edgeArgs = string.Format(
                "--kiosk {0} --edge-kiosk-type=public-browsing --kiosk-idle-timeout-minutes={1}",
                quotedStartUrl,
                idleTimeoutMinutes);

            if (scaleArg != null)
            {
                edgeArgs += " --force-device-scale-factor=" + scaleArg;
            }

            return edgeArgs;
        }

        public static string BuildConfigurationXml(
            string edgeExecutablePath,
            string startUrl,
            int idleTimeoutMinutes,
            string displayName)
        {
            return BuildConfigurationXml(
                edgeExecutablePath,
                startUrl,
                idleTimeoutMinutes,
                displayName,
                DefaultEdgeScalePercent);
        }

        public static string BuildConfigurationXml(
            string edgeExecutablePath,
            string startUrl,
            int idleTimeoutMinutes,
            string displayName,
            int edgeScalePercent)
        {
            if (string.IsNullOrWhiteSpace(edgeExecutablePath))
            {
                throw new ArgumentException("Edge executable path is required.", "edgeExecutablePath");
            }
            if (string.IsNullOrWhiteSpace(startUrl))
            {
                throw new ArgumentException("Start URL is required.", "startUrl");
            }
            if (idleTimeoutMinutes < 0 || idleTimeoutMinutes > 1440)
            {
                throw new ArgumentOutOfRangeException("idleTimeoutMinutes", "Must be between 0 and 1440.");
            }
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = DefaultDisplayName;
            }

            string edgeArgs = BuildEdgeArguments(startUrl, idleTimeoutMinutes, edgeScalePercent);

            XNamespace ns = NsDefault;
            XNamespace rs5 = NsRs5;
            XNamespace v4 = NsV4;

            XDocument doc = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement(ns + "AssignedAccessConfiguration",
                    new XAttribute("xmlns", NsDefault),
                    new XAttribute(XNamespace.Xmlns + "rs5", NsRs5),
                    new XAttribute(XNamespace.Xmlns + "v4", NsV4),
                    new XElement(ns + "Profiles",
                        new XElement(ns + "Profile",
                            new XAttribute("Id", ProfileId),
                            new XElement(ns + "KioskModeApp",
                                new XAttribute(v4 + "ClassicAppPath", edgeExecutablePath),
                                new XAttribute(v4 + "ClassicAppArguments", edgeArgs)))),
                    new XElement(ns + "Configs",
                        new XElement(ns + "Config",
                            new XElement(ns + "AutoLogonAccount",
                                new XAttribute(rs5 + "DisplayName", displayName)),
                            new XElement(ns + "DefaultProfile",
                                new XAttribute("Id", ProfileId))))));

            using (Utf8StringWriter sw = new Utf8StringWriter())
            {
                doc.Save(sw);
                return sw.ToString();
            }
        }

        public static AssignedAccessState ClassifyConfigurationXml(string decodedXml)
        {
            return ClassifyAssignedAccess(decodedXml, null);
        }

        public static AssignedAccessState ClassifyAssignedAccess(string decodedXml, string legacyKioskModeApp)
        {
            if (string.IsNullOrWhiteSpace(decodedXml))
            {
                return string.IsNullOrWhiteSpace(legacyKioskModeApp)
                    ? AssignedAccessState.None
                    : AssignedAccessState.ExternalKiosk;
            }

            try
            {
                XDocument doc = XDocument.Parse(decodedXml);
                XNamespace ns = NsDefault;
                XNamespace v3 = NsV3;
                XElement root = doc.Root;
                if (root == null || root.Name != (ns + "AssignedAccessConfiguration"))
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                List<XElement> profiles = new List<XElement>(root.Elements(ns + "Profiles").Elements(ns + "Profile"));
                if (profiles.Count != 1)
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                XAttribute profileAttr = profiles[0].Attribute("Id");
                if (profileAttr == null || !string.Equals(profileAttr.Value.Trim(), ProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                List<XElement> configsElements = new List<XElement>(root.Elements(ns + "Configs"));
                if (HasElement(configsElements.Elements(v3 + "GlobalProfile")))
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                List<XElement> configs = new List<XElement>(configsElements.Elements(ns + "Config"));
                if (configs.Count != 1)
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                XElement cfg = configs[0];
                if (HasElement(cfg.Elements(ns + "Account")) ||
                    HasElement(cfg.Elements(ns + "UserGroup")))
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                List<XElement> autoLogons = new List<XElement>(cfg.Elements(ns + "AutoLogonAccount"));
                List<XElement> defaultProfiles = new List<XElement>(cfg.Elements(ns + "DefaultProfile"));
                if (autoLogons.Count != 1 || defaultProfiles.Count != 1)
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                XAttribute defaultProfileAttr = defaultProfiles[0].Attribute("Id");
                if (defaultProfileAttr == null || !string.Equals(defaultProfileAttr.Value.Trim(), ProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    return AssignedAccessState.ExternalKiosk;
                }

                return AssignedAccessState.ManagedByKioskSetup;
            }
            catch
            {
                return AssignedAccessState.ExternalKiosk;
            }
        }

        public static bool DoesConfigurationMatchExpected(string expectedXml, string actualXml)
        {
            if (ClassifyConfigurationXml(actualXml) != AssignedAccessState.ManagedByKioskSetup)
            {
                return false;
            }

            try
            {
                XDocument expDoc = XDocument.Parse(expectedXml);
                XDocument actDoc = XDocument.Parse(actualXml);
                XNamespace ns = NsDefault;
                XNamespace v4 = NsV4;

                XElement expApp = GetFirstElement(expDoc.Root.Elements(ns + "Profiles").Elements(ns + "Profile").Elements(ns + "KioskModeApp"));
                XElement actApp = GetFirstElement(actDoc.Root.Elements(ns + "Profiles").Elements(ns + "Profile").Elements(ns + "KioskModeApp"));
                if (expApp == null || actApp == null)
                {
                    return false;
                }

                string expPath = GetAttrValue(expApp, v4 + "ClassicAppPath");
                string actPath = GetAttrValue(actApp, v4 + "ClassicAppPath");
                string expArgs = GetAttrValue(expApp, v4 + "ClassicAppArguments");
                string actArgs = GetAttrValue(actApp, v4 + "ClassicAppArguments");
                string expDisplay = ExtractDisplayNameFromXml(expectedXml);
                string actDisplay = ExtractDisplayNameFromXml(actualXml);

                return string.Equals(expPath, actPath, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(expArgs, actArgs, StringComparison.Ordinal) &&
                       string.Equals(expDisplay, actDisplay, StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private static bool HasElement(IEnumerable<XElement> elements)
        {
            foreach (XElement el in elements)
            {
                return true;
            }
            return false;
        }

        private static string GetAttrValue(XElement element, XName attrName)
        {
            XAttribute attr = element.Attribute(attrName);
            return attr == null ? null : attr.Value;
        }

        public static string ExtractDisplayNameFromXml(string decodedXml)
        {
            if (string.IsNullOrWhiteSpace(decodedXml))
            {
                return null;
            }

            try
            {
                XDocument doc = XDocument.Parse(decodedXml);
                XNamespace ns = NsDefault;
                XNamespace rs5 = NsRs5;
                XElement autoLogon = GetFirstElement(doc.Descendants(ns + "AutoLogonAccount"));
                if (autoLogon != null)
                {
                    XAttribute attr = autoLogon.Attribute(rs5 + "DisplayName");
                    if (attr != null)
                    {
                        return attr.Value;
                    }
                }
            }
            catch
            {
                // Keep null if XML cannot be parsed.
            }
            return null;
        }

        private static XElement GetFirstElement(IEnumerable<XElement> elements)
        {
            foreach (XElement el in elements)
            {
                return el;
            }
            return null;
        }

        public static string ExtractEdgeArgumentsFromXml(string decodedXml)
        {
            if (string.IsNullOrWhiteSpace(decodedXml))
            {
                return null;
            }

            try
            {
                XDocument doc = XDocument.Parse(decodedXml);
                XNamespace ns = NsDefault;
                XNamespace v4 = NsV4;
                XElement app = GetFirstElement(doc.Root.Elements(ns + "Profiles").Elements(ns + "Profile").Elements(ns + "KioskModeApp"));
                if (app != null)
                {
                    return GetAttrValue(app, v4 + "ClassicAppArguments");
                }
            }
            catch
            {
                // Ignore parse error.
            }
            return null;
        }

        /// <summary>
        /// Parses the startup URI immediately following the exact --kiosk option in Edge arguments,
        /// handling quoted/unquoted values without confusing --kiosk-idle-timeout-minutes or other flags.
        /// </summary>
        public static string ExtractKioskStartUrlFromArguments(string edgeArgs)
        {
            if (string.IsNullOrWhiteSpace(edgeArgs))
            {
                return null;
            }

            List<string> tokens = TokenizeCommandLineArguments(edgeArgs);
            for (int i = 0; i < tokens.Count; i++)
            {
                string tok = tokens[i];
                if (string.Equals(tok, "--kiosk", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < tokens.Count)
                    {
                        string next = tokens[i + 1];
                        if (!string.IsNullOrWhiteSpace(next) && !next.StartsWith("--", StringComparison.Ordinal))
                        {
                            return ValidateAbsoluteStartUri(next);
                        }
                    }
                    return null;
                }
                if (tok.StartsWith("--kiosk=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = tok.Substring("--kiosk=".Length);
                    return ValidateAbsoluteStartUri(val);
                }
            }
            return null;
        }

        private static string ValidateAbsoluteStartUri(string rawCandidate)
        {
            if (string.IsNullOrWhiteSpace(rawCandidate))
            {
                return null;
            }
            string trimmed = rawCandidate.Trim();
            Uri parsed;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out parsed))
            {
                return null;
            }
            return trimmed;
        }

        private static List<string> TokenizeCommandLineArguments(string commandLine)
        {
            List<string> tokens = new List<string>();
            if (string.IsNullOrEmpty(commandLine))
            {
                return tokens;
            }

            StringBuilder current = new StringBuilder();
            bool inQuotes = false;
            bool hasToken = false;

            for (int i = 0; i < commandLine.Length; i++)
            {
                char ch = commandLine[i];
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    hasToken = true;
                }
                else if (char.IsWhiteSpace(ch) && !inQuotes)
                {
                    if (hasToken)
                    {
                        tokens.Add(current.ToString());
                        current.Length = 0;
                        hasToken = false;
                    }
                }
                else
                {
                    current.Append(ch);
                    hasToken = true;
                }
            }

            if (hasToken)
            {
                tokens.Add(current.ToString());
            }

            return tokens;
        }

        public static int? ExtractIdleTimeoutFromArguments(string edgeArgs)
        {
            if (string.IsNullOrWhiteSpace(edgeArgs))
            {
                return null;
            }
            const string token = "--kiosk-idle-timeout-minutes=";
            int idx = edgeArgs.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return null;
            }
            int start = idx + token.Length;
            int end = start;
            while (end < edgeArgs.Length && char.IsDigit(edgeArgs[end]))
            {
                end++;
            }
            if (end == start)
            {
                return null;
            }
            int minutes;
            if (int.TryParse(edgeArgs.Substring(start, end - start), out minutes))
            {
                return minutes;
            }
            return null;
        }

        public static int ExtractEdgeScalePercentFromArguments(string edgeArgs)
        {
            if (string.IsNullOrWhiteSpace(edgeArgs))
            {
                return DefaultEdgeScalePercent;
            }
            const string token = "--force-device-scale-factor=";
            int idx = edgeArgs.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return DefaultEdgeScalePercent;
            }
            int start = idx + token.Length;
            int end = start;
            while (end < edgeArgs.Length && !char.IsWhiteSpace(edgeArgs[end]))
            {
                end++;
            }
            string raw = edgeArgs.Substring(start, end - start).Trim();
            if (raw == "1" || raw == "1.0")
            {
                return 100;
            }
            if (raw == "1.25")
            {
                return 125;
            }
            if (raw == "1.5" || raw == "1.50")
            {
                return 150;
            }
            return DefaultEdgeScalePercent;
        }

        public static WindowsVersionInfo GetWindowsVersionInfo()
        {
            WindowsVersionInfo info = new WindowsVersionInfo();
            info.OsVersion = Environment.OSVersion.Version;
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey cv = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false))
                {
                    if (cv != null)
                    {
                        info.ProductName = Convert.ToString(cv.GetValue("ProductName", string.Empty));
                        info.EditionId = Convert.ToString(cv.GetValue("EditionID", string.Empty));
                        info.DisplayVersion = Convert.ToString(cv.GetValue("DisplayVersion", string.Empty));
                        string buildStr = Convert.ToString(cv.GetValue("CurrentBuildNumber", string.Empty));
                        int build;
                        if (int.TryParse(buildStr, out build))
                        {
                            info.BuildNumber = build;
                        }
                        if (string.IsNullOrEmpty(info.DisplayVersion))
                        {
                            info.DisplayVersion = Convert.ToString(cv.GetValue("ReleaseId", string.Empty));
                        }
                    }
                }
            }
            catch
            {
                // Fallback to Environment.OSVersion below.
            }

            if (info.BuildNumber == 0)
            {
                info.BuildNumber = info.OsVersion.Build;
            }

            // Windows 11 reports build >= 22000 even when Registry ProductName still reads "Windows 10 ...".
            string displayName = info.ProductName;
            if (info.BuildNumber >= 22000 && !string.IsNullOrEmpty(displayName))
            {
                displayName = displayName.Replace("Windows 10", "Windows 11");
            }
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = info.OsVersion.ToString();
            }
            info.DisplayName = displayName;

            string edition = (info.EditionId ?? string.Empty).Trim();
            bool isHomeEdition =
                string.Equals(edition, "Core", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(edition, "CoreN", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(edition, "CoreSingleLanguage", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(edition, "CoreCountrySpecific", StringComparison.OrdinalIgnoreCase) ||
                displayName.IndexOf(" Home", StringComparison.OrdinalIgnoreCase) >= 0;

            info.IsSupported = !isHomeEdition && info.OsVersion.Major >= 10 && info.BuildNumber >= 22000;
            if (isHomeEdition)
            {
                info.SupportNote = "偵測為 Windows Home 版本，不支援 Assigned Access（需 Pro / Education / Enterprise）。";
            }
            else if (info.BuildNumber < 22000)
            {
                info.SupportNote = "系統版本低於 Windows 11 (Build 22000)，不在 V1 正式支援基準內。";
            }
            else
            {
                info.SupportNote = "支援 Assigned Access";
            }
            return info;
        }

        public static KioskAccessResult Query()
        {
            RequireAdministrator();
            return RunSystemOperation("query", null);
        }

        public static KioskAccessResult Apply(
            string edgeExecutablePath,
            string startUrl,
            int idleTimeoutMinutes,
            string displayName)
        {
            return Apply(edgeExecutablePath, startUrl, idleTimeoutMinutes, displayName, DefaultEdgeScalePercent);
        }

        public static KioskAccessResult Apply(
            string edgeExecutablePath,
            string startUrl,
            int idleTimeoutMinutes,
            string displayName,
            int edgeScalePercent)
        {
            RequireAdministrator();
            string xml = BuildConfigurationXml(edgeExecutablePath, startUrl, idleTimeoutMinutes, displayName, edgeScalePercent);
            return RunSystemOperation("set", xml);
        }

        public static KioskAccessResult Clear()
        {
            RequireAdministrator();
            return RunSystemOperation("clear", null);
        }

        private static void RequireAdministrator()
        {
            if (!IsAdministrator())
            {
                throw new UnauthorizedAccessException("Administrator privileges are required to operate Assigned Access.");
            }
        }

        private static KioskAccessResult RunSystemOperation(string mode, string payloadXml)
        {
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "KioskSetup");
            string tempRoot = Path.Combine(baseDir, "Temp");
            string runDir = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
            string taskName = "KioskSetup_Once_" + Guid.NewGuid().ToString("N").Substring(0, 12);

            KioskAccessResult result = new KioskAccessResult();
            string psExe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

            string scriptPath = Path.Combine(runDir, "bridge.ps1");
            string payloadPath = Path.Combine(runDir, "payload.xml");
            string resultPath = Path.Combine(runDir, "result.json");
            bool taskRegistered = false;
            bool timedOut = false;

            try
            {
                Directory.CreateDirectory(runDir);
                ApplyAdminAndSystemOnlyAcl(runDir);

                UTF8Encoding utf8NoBom = new UTF8Encoding(false);
                if (!string.IsNullOrEmpty(payloadXml))
                {
                    File.WriteAllText(payloadPath, payloadXml, utf8NoBom);
                }

                string scriptContent = BuildBridgePowerShellScript(
                    mode,
                    payloadPath,
                    resultPath,
                    ProfileId);
                File.WriteAllText(scriptPath, scriptContent, new UTF8Encoding(true));

                // Register one-shot SYSTEM task without triggers.
                string registerCmd = string.Format(
                    "$ErrorActionPreference='Stop'; " +
                    "$action = New-ScheduledTaskAction -Execute '{0}' -Argument '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{1}\"'; " +
                    "$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest; " +
                    "Register-ScheduledTask -TaskName '{2}' -Action $action -Principal $principal -Force | Out-Null; " +
                    "Start-ScheduledTask -TaskName '{2}';",
                    EscapePsSingleQuoted(psExe),
                    EscapePsSingleQuoted(scriptPath),
                    EscapePsSingleQuoted(taskName));

                taskRegistered = true;
                RunPowerShellEncoded(psExe, registerCmd, true);

                // Single bounded wait for the one-shot task to finish (no retry, no background service).
                bool finished = WaitForScheduledTaskCompletion(psExe, taskName, int.Parse(SystemTaskTimeoutSeconds));
                if (!finished)
                {
                    timedOut = true;
                    result.Ok = false;
                    result.OutcomeIndeterminate = true;
                    result.Error = string.Format(
                        "One-shot SYSTEM task '{0}' did not finish within {1} seconds; final system outcome is indeterminate.",
                        taskName,
                        SystemTaskTimeoutSeconds);
                    return result;
                }

                if (!File.Exists(resultPath))
                {
                    result.Ok = false;
                    result.OutcomeIndeterminate = true;
                    result.Error = "SYSTEM task finished but did not produce result.json; final system outcome is indeterminate.";
                    return result;
                }

                string json = File.ReadAllText(resultPath, Encoding.UTF8);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> dict = serializer.Deserialize<Dictionary<string, object>>(json);

                result.Ok = GetBool(dict, "ok");
                result.Error = GetString(dict, "error");
                result.ConfigurationXml = GetString(dict, "configurationXml");
                result.LegacyKioskModeApp = GetString(dict, "legacyKioskModeApp");
                result.State = ClassifyAssignedAccess(result.ConfigurationXml, result.LegacyKioskModeApp);
                result.DisplayName = ExtractDisplayNameFromXml(result.ConfigurationXml);
                result.KioskAccount = GetString(dict, "kioskAccount");
                result.KioskSid = GetString(dict, "kioskSid");
                result.ResolvedFrom = GetString(dict, "resolvedFrom");
                result.Diagnostics = GetString(dict, "diagnostics");
                result.AlreadyEmpty = GetBool(dict, "alreadyEmpty");
                result.OutcomeIndeterminate = GetBool(dict, "outcomeIndeterminate");

                // A-03: verify read-back matches expected outcome for set / clear.
                if (result.Ok && string.Equals(mode, "set", StringComparison.OrdinalIgnoreCase))
                {
                    if (!DoesConfigurationMatchExpected(payloadXml, result.ConfigurationXml))
                    {
                        result.Ok = false;
                        result.Error = "Assigned Access set read-back verification failed: configuration does not match expected profile/arguments/display name.";
                    }
                }
                else if (result.Ok && string.Equals(mode, "clear", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(result.ConfigurationXml) || !string.IsNullOrWhiteSpace(result.LegacyKioskModeApp))
                    {
                        result.Ok = false;
                        result.Error = "Assigned Access clear read-back verification failed: Configuration or KioskModeApp is still non-empty.";
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                result.Ok = false;
                result.Error = ex.Message;
                return result;
            }
            finally
            {
                List<string> cleanupErrors = new List<string>();
                if (taskRegistered)
                {
                    try
                    {
                        string stopAndUnregisterCmd = BuildTaskCleanupCommand(taskName, timedOut);
                        RunPowerShellEncoded(psExe, stopAndUnregisterCmd, true);
                    }
                    catch (Exception ex)
                    {
                        cleanupErrors.Add("Task cleanup failed: " + ex.Message);
                    }
                }

                try
                {
                    if (Directory.Exists(runDir))
                    {
                        Directory.Delete(runDir, true);
                    }
                    TryDeleteEmptyDirectory(tempRoot);
                    TryDeleteEmptyDirectory(baseDir);
                }
                catch (Exception ex)
                {
                    cleanupErrors.Add("Delete temp dir failed: " + ex.Message);
                }

                result.CleanupSucceeded = cleanupErrors.Count == 0;
                result.CleanupError = cleanupErrors.Count == 0 ? null : string.Join("; ", cleanupErrors.ToArray());
            }
        }

        private static string BuildTaskCleanupCommand(string taskName, bool stopIfRunning)
        {
            string escaped = EscapePsSingleQuoted(taskName);
            StringBuilder sb = new StringBuilder();
            sb.Append("$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; ");
            sb.Append("$t = @(Get-ScheduledTask -ErrorAction Stop | Where-Object { $_.TaskName -eq '" + escaped + "' -and $_.TaskPath -eq '\\' }); ");
            sb.Append("if ($t.Count -gt 0) { ");
            if (stopIfRunning)
            {
                sb.Append("if ($t[0].State -eq 'Running') { Stop-ScheduledTask -TaskName '" + escaped + "' -ErrorAction Stop }; ");
            }
            sb.Append("Unregister-ScheduledTask -TaskName '" + escaped + "' -Confirm:$false -ErrorAction Stop; ");
            sb.Append("$remain = @(Get-ScheduledTask -ErrorAction Stop | Where-Object { $_.TaskName -eq '" + escaped + "' -and $_.TaskPath -eq '\\' }); ");
            sb.Append("if ($remain.Count -gt 0) { throw 'Scheduled task still exists after unregister.' }; ");
            sb.Append("}");
            return sb.ToString();
        }

        private static bool WaitForScheduledTaskCompletion(string psExe, string taskName, int timeoutSeconds)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string queryCmd = string.Format(
                "$t = Get-ScheduledTask -TaskName '{0}' -ErrorAction Stop; $t.State.ToString()",
                EscapePsSingleQuoted(taskName));

            while (sw.Elapsed.TotalSeconds < timeoutSeconds)
            {
                string state = RunPowerShellEncoded(psExe, queryCmd, false);
                if (state != null)
                {
                    string trimmed = state.Trim();
                    if (string.Equals(trimmed, "Ready", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(trimmed, "Disabled", StringComparison.OrdinalIgnoreCase))
                    {
                        // Confirm LastRunTime is no longer the sentinel never-run year (1999).
                        string infoCmd = string.Format(
                            "(Get-ScheduledTaskInfo -TaskName '{0}' -ErrorAction Stop).LastRunTime.Year",
                            EscapePsSingleQuoted(taskName));
                        string yearStr = RunPowerShellEncoded(psExe, infoCmd, false);
                        int year;
                        if (int.TryParse((yearStr ?? string.Empty).Trim(), out year) && year >= 2000)
                        {
                            return true;
                        }
                    }
                }
                Thread.Sleep(500);
            }

            return false;
        }

        private static string RunPowerShellEncoded(string psExe, string script, bool throwOnError)
        {
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return RunProcessCapture(psExe, "-NoProfile -NonInteractive -EncodedCommand " + encoded, throwOnError);
        }

        private static string RunProcessCapture(string exePath, string arguments, bool throwOnError)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exePath;
            psi.Arguments = arguments;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            using (Process p = Process.Start(psi))
            {
                if (p == null)
                {
                    if (throwOnError)
                    {
                        throw new InvalidOperationException("Failed to start " + exePath);
                    }
                    return null;
                }

                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();

                if (p.ExitCode != 0 && throwOnError)
                {
                    throw new InvalidOperationException(
                        string.Format("Command failed (exit {0}): {1}{2}",
                            p.ExitCode,
                            stderr.Trim(),
                            string.IsNullOrWhiteSpace(stdout) ? string.Empty : " | " + stdout.Trim()));
                }

                return stdout;
            }
        }

        private static string BuildBridgePowerShellScript(
            string mode,
            string payloadPath,
            string resultPath,
            string profileId)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$mode = '" + EscapePsSingleQuoted(mode) + "'");
            sb.AppendLine("$payloadPath = '" + EscapePsSingleQuoted(payloadPath) + "'");
            sb.AppendLine("$resultPath = '" + EscapePsSingleQuoted(resultPath) + "'");
            sb.AppendLine("$profileId = '" + EscapePsSingleQuoted(profileId) + "'");
            sb.AppendLine();
            sb.AppendLine("function Write-ResultJson($obj) {");
            sb.AppendLine("    $json = $obj | ConvertTo-Json -Depth 6 -Compress");
            sb.AppendLine("    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)");
            sb.AppendLine("    [System.IO.File]::WriteAllText($resultPath, $json, $utf8NoBom)");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("function Get-LocalUserSnapshot {");
            sb.AppendLine("    $list = @()");
            sb.AppendLine("    foreach ($u in @(Get-LocalUser -ErrorAction SilentlyContinue)) {");
            sb.AppendLine("        $list += [PSCustomObject]@{ Name = $u.Name; SID = $u.SID.Value; FullName = [string]$u.FullName; Enabled = [bool]$u.Enabled }");
            sb.AppendLine("    }");
            sb.AppendLine("    return $list");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("function Get-AdminSidSet {");
            sb.AppendLine("    $set = @()");
            sb.AppendLine("    $admGroup = Get-LocalGroup -SID 'S-1-5-32-544' -ErrorAction Stop");
            sb.AppendLine("    foreach ($m in @(Get-LocalGroupMember -Group $admGroup -ErrorAction Stop)) {");
            sb.AppendLine("        if ($null -ne $m -and $null -ne $m.SID -and -not [string]::IsNullOrEmpty([string]$m.SID.Value)) { $set += [string]$m.SID.Value }");
            sb.AppendLine("    }");
            sb.AppendLine("    return $set");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("function Get-AssignedAccessState($xmlText, $legacyApp, $expectedProfileId) {");
            sb.AppendLine("    if ([string]::IsNullOrWhiteSpace($xmlText)) {");
            sb.AppendLine("        if (-not [string]::IsNullOrWhiteSpace($legacyApp)) { return 'ExternalKiosk' }");
            sb.AppendLine("        return 'None'");
            sb.AppendLine("    }");
            sb.AppendLine("    try {");
            sb.AppendLine("        [xml]$doc = $xmlText");
            sb.AppendLine("        $nsUri = 'http://schemas.microsoft.com/AssignedAccess/2017/config'");
            sb.AppendLine("        $root = $doc.DocumentElement");
            sb.AppendLine("        if ($null -eq $root -or $root.LocalName -ne 'AssignedAccessConfiguration' -or $root.NamespaceURI -ne $nsUri) { return 'ExternalKiosk' }");
            sb.AppendLine("        $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)");
            sb.AppendLine("        $ns.AddNamespace('aa', $nsUri)");
            sb.AppendLine("        $ns.AddNamespace('v3', 'http://schemas.microsoft.com/AssignedAccess/2020/config')");
            sb.AppendLine("        $profiles = @($doc.SelectNodes('/aa:AssignedAccessConfiguration/aa:Profiles/aa:Profile', $ns))");
            sb.AppendLine("        if ($profiles.Count -ne 1) { return 'ExternalKiosk' }");
            sb.AppendLine("        $pidAttr = [string]$profiles[0].GetAttribute('Id')");
            sb.AppendLine("        if (-not [string]::Equals($pidAttr.Trim(), $expectedProfileId, [System.StringComparison]::OrdinalIgnoreCase)) { return 'ExternalKiosk' }");
            sb.AppendLine("        if (@($doc.SelectNodes('/aa:AssignedAccessConfiguration/aa:Configs/v3:GlobalProfile', $ns)).Count -gt 0) { return 'ExternalKiosk' }");
            sb.AppendLine("        $configs = @($doc.SelectNodes('/aa:AssignedAccessConfiguration/aa:Configs/aa:Config', $ns))");
            sb.AppendLine("        if ($configs.Count -ne 1) { return 'ExternalKiosk' }");
            sb.AppendLine("        $cfg = $configs[0]");
            sb.AppendLine("        if (@($cfg.SelectNodes('aa:Account | aa:UserGroup', $ns)).Count -gt 0) { return 'ExternalKiosk' }");
            sb.AppendLine("        $autoLogons = @($cfg.SelectNodes('aa:AutoLogonAccount', $ns))");
            sb.AppendLine("        $defProfiles = @($cfg.SelectNodes('aa:DefaultProfile', $ns))");
            sb.AppendLine("        if ($autoLogons.Count -ne 1 -or $defProfiles.Count -ne 1) { return 'ExternalKiosk' }");
            sb.AppendLine("        $dpAttr = [string]$defProfiles[0].GetAttribute('Id')");
            sb.AppendLine("        if (-not [string]::Equals($dpAttr.Trim(), $expectedProfileId, [System.StringComparison]::OrdinalIgnoreCase)) { return 'ExternalKiosk' }");
            sb.AppendLine("        return 'ManagedByKioskSetup'");
            sb.AppendLine("    } catch {");
            sb.AppendLine("        return 'ExternalKiosk'");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("function Resolve-KioskAccount($preUsers, $postUsers, $targetDisplayName, $isSetMode) {");
            sb.AppendLine("    $diag = @()");
            sb.AppendLine("    $signals = @()");
            sb.AppendLine("    $conflicts = @()");
            sb.AppendLine("    $adminSids = $null");
            sb.AppendLine("    try {");
            sb.AppendLine("        $adminSids = @(Get-AdminSidSet)");
            sb.AppendLine("    } catch {");
            sb.AppendLine("        return [PSCustomObject]@{ Account=$null; SID=$null; From=$null; Diagnostics=('AdminGroupLookupFailed=' + $_.Exception.Message) }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    $preSids = @{}");
            sb.AppendLine("    if ($null -ne $preUsers) {");
            sb.AppendLine("        foreach ($u in @($preUsers)) {");
            sb.AppendLine("            if ($null -ne $u -and -not [string]::IsNullOrEmpty([string]$u.SID)) { $preSids[$u.SID] = $true }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    $newUsers = @()");
            sb.AppendLine("    if ($null -ne $preUsers) {");
            sb.AppendLine("        foreach ($u in @($postUsers)) {");
            sb.AppendLine("            if ($null -ne $u -and -not [string]::IsNullOrEmpty([string]$u.SID) -and -not $preSids.ContainsKey($u.SID) -and $u.Enabled) { $newUsers += $u }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("    $diag += ('NewEnabledUsers=' + (($newUsers | ForEach-Object { $_.Name + '(' + $_.SID + ',Full=' + $_.FullName + ')' }) -join ';'))");
            sb.AppendLine("    $newStdUsers = @($newUsers | Where-Object { $adminSids -notcontains $_.SID })");
            sb.AppendLine("    if ($isSetMode -and $newUsers.Count -gt 0) {");
            sb.AppendLine("        if ($newStdUsers.Count -eq 1) {");
            sb.AppendLine("            $signals += [PSCustomObject]@{ Source='NewlyCreatedLocalUser'; Account=$newStdUsers[0].Name; SID=$newStdUsers[0].SID }");
            sb.AppendLine("        } elseif ($newStdUsers.Count -gt 1 -and -not [string]::IsNullOrEmpty($targetDisplayName)) {");
            sb.AppendLine("            $byName = @($newStdUsers | Where-Object { $_.FullName -eq $targetDisplayName })");
            sb.AppendLine("            if ($byName.Count -eq 1) { $signals += [PSCustomObject]@{ Source='NewlyCreatedLocalUser+DisplayName'; Account=$byName[0].Name; SID=$byName[0].SID } }");
            sb.AppendLine("            else { $conflicts += ('AmbiguousNewUsers=' + $newStdUsers.Count) }");
            sb.AppendLine("        } else {");
            sb.AppendLine("            $conflicts += ('InvalidNewUsers=' + $newUsers.Count + ',Std=' + $newStdUsers.Count)");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    $aaCmd = $null");
            sb.AppendLine("    if ($null -ne (Get-Command Get-AssignedAccess -ErrorAction SilentlyContinue)) {");
            sb.AppendLine("        try { $aaCmd = Get-AssignedAccess -ErrorAction SilentlyContinue } catch { $diag += ('Get-AssignedAccessErr=' + $_.Exception.Message) }");
            sb.AppendLine("    }");
            sb.AppendLine("    if ($null -ne $aaCmd -and -not [string]::IsNullOrWhiteSpace([string]$aaCmd.UserSID)) {");
            sb.AppendLine("        $aaSid = [string]$aaCmd.UserSID");
            sb.AppendLine("        $diag += ('Get-AssignedAccess.UserSID=' + $aaSid + ',UserName=' + [string]$aaCmd.UserName)");
            sb.AppendLine("        $match = @($postUsers | Where-Object { $null -ne $_ -and $_.Enabled -and $_.SID -eq $aaSid })");
            sb.AppendLine("        if ($match.Count -eq 1) {");
            sb.AppendLine("            if ($adminSids -contains $match[0].SID) {");
            sb.AppendLine("                $conflicts += ('Get-AssignedAccessIsAdmin=' + $aaSid)");
            sb.AppendLine("            } elseif (-not [string]::IsNullOrEmpty($targetDisplayName) -and -not [string]::IsNullOrEmpty($match[0].FullName) -and $match[0].FullName -ne $targetDisplayName) {");
            sb.AppendLine("                $conflicts += ('Get-AssignedAccessDisplayNameMismatch=' + $match[0].FullName)");
            sb.AppendLine("            } else {");
            sb.AppendLine("                $signals += [PSCustomObject]@{ Source='Get-AssignedAccess'; Account=$match[0].Name; SID=$match[0].SID }");
            sb.AppendLine("            }");
            sb.AppendLine("        } else {");
            sb.AppendLine("            $conflicts += ('Get-AssignedAccessUserMissing=' + $aaSid)");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    $wlKey = Get-ItemProperty -Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon' -ErrorAction SilentlyContinue");
            sb.AppendLine("    $autoAdmin = if ($null -ne $wlKey) { [string]$wlKey.AutoAdminLogon } else { '' }");
            sb.AppendLine("    $defUser = if ($null -ne $wlKey) { [string]$wlKey.DefaultUserName } else { '' }");
            sb.AppendLine("    $diag += ('Winlogon.AutoAdminLogon=' + $autoAdmin + ',DefaultUserName=' + $defUser)");
            sb.AppendLine("    if ($autoAdmin -eq '1' -and -not [string]::IsNullOrEmpty($defUser)) {");
            sb.AppendLine("        $byDef = @($postUsers | Where-Object { $null -ne $_ -and $_.Enabled -and $_.Name -eq $defUser })");
            sb.AppendLine("        if ($byDef.Count -eq 1) {");
            sb.AppendLine("            if ($adminSids -contains $byDef[0].SID) {");
            sb.AppendLine("                $conflicts += ('WinlogonDefaultUserIsAdmin=' + $byDef[0].Name)");
            sb.AppendLine("            } else {");
            sb.AppendLine("                $signals += [PSCustomObject]@{ Source='Winlogon.DefaultUserName'; Account=$byDef[0].Name; SID=$byDef[0].SID }");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    if (-not [string]::IsNullOrEmpty($targetDisplayName)) {");
            sb.AppendLine("        $byFull = @($postUsers | Where-Object { $null -ne $_ -and $_.Enabled -and $_.FullName -eq $targetDisplayName -and ($adminSids -notcontains $_.SID) })");
            sb.AppendLine("        $diag += ('DisplayNameMatches=' + (($byFull | ForEach-Object { $_.Name + '(' + $_.SID + ')' }) -join ';'))");
            sb.AppendLine("        if ($byFull.Count -eq 1) {");
            sb.AppendLine("            $signals += [PSCustomObject]@{ Source='LocalUser.FullName'; Account=$byFull[0].Name; SID=$byFull[0].SID }");
            sb.AppendLine("        } elseif ($byFull.Count -gt 1) {");
            sb.AppendLine("            $conflicts += ('AmbiguousDisplayNameMatches=' + $byFull.Count)");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    $diag += ('AllUsersCount=' + @($postUsers).Count)");
            sb.AppendLine("    $diag += ('Signals=' + (($signals | ForEach-Object { $_.Source + ':' + $_.Account + '(' + $_.SID + ')' }) -join ';'))");
            sb.AppendLine("    if ($conflicts.Count -gt 0) {");
            sb.AppendLine("        $diag += ('Conflicts=' + ($conflicts -join ';'))");
            sb.AppendLine("        return [PSCustomObject]@{ Account=$null; SID=$null; From=$null; Diagnostics=($diag -join ' | ') }");
            sb.AppendLine("    }");
            sb.AppendLine("    if ($signals.Count -eq 0) {");
            sb.AppendLine("        return [PSCustomObject]@{ Account=$null; SID=$null; From=$null; Diagnostics=($diag -join ' | ') }");
            sb.AppendLine("    }");
            sb.AppendLine("    $uniqueSids = @($signals | ForEach-Object { $_.SID } | Select-Object -Unique)");
            sb.AppendLine("    if ($uniqueSids.Count -ne 1) {");
            sb.AppendLine("        $diag += ('ConflictSids=' + ($uniqueSids -join ','))");
            sb.AppendLine("        return [PSCustomObject]@{ Account=$null; SID=$null; From=$null; Diagnostics=($diag -join ' | ') }");
            sb.AppendLine("    }");
            sb.AppendLine("    $hasNewSignal = @($signals | Where-Object { $_.Source -like 'NewlyCreatedLocalUser*' }).Count -gt 0");
            sb.AppendLine("    if (-not $hasNewSignal -and $signals.Count -lt 2) {");
            sb.AppendLine("        $diag += ('InsufficientCorroboration=' + $signals[0].Source)");
            sb.AppendLine("        return [PSCustomObject]@{ Account=$null; SID=$null; From=$null; Diagnostics=($diag -join ' | ') }");
            sb.AppendLine("    }");
            sb.AppendLine("    $chosen = $signals[0]");
            sb.AppendLine("    $sourcesText = (($signals | ForEach-Object { $_.Source }) -join '+')");
            sb.AppendLine("    return [PSCustomObject]@{ Account=$chosen.Account; SID=$chosen.SID; From=$sourcesText; Diagnostics=($diag -join ' | ') }");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("function Extract-DisplayName($xmlText) {");
            sb.AppendLine("    if ([string]::IsNullOrWhiteSpace($xmlText)) { return '' }");
            sb.AppendLine("    try {");
            sb.AppendLine("        [xml]$doc = $xmlText");
            sb.AppendLine("        $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)");
            sb.AppendLine("        $ns.AddNamespace('aa', 'http://schemas.microsoft.com/AssignedAccess/2017/config')");
            sb.AppendLine("        $ns.AddNamespace('rs5', 'http://schemas.microsoft.com/AssignedAccess/201810/config')");
            sb.AppendLine("        $node = $doc.SelectSingleNode('/aa:AssignedAccessConfiguration/aa:Configs/aa:Config/aa:AutoLogonAccount', $ns)");
            sb.AppendLine("        if ($null -ne $node) { return [string]$node.GetAttribute('DisplayName', 'http://schemas.microsoft.com/AssignedAccess/201810/config') }");
            sb.AppendLine("    } catch {}");
            sb.AppendLine("    return ''");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("function Get-LegacyKioskModeApp($instance) {");
            sb.AppendLine("    try {");
            sb.AppendLine("        $prop = $instance.PSObject.Properties['KioskModeApp']");
            sb.AppendLine("        if ($null -ne $prop -and $null -ne $prop.Value) { return [string]$prop.Value }");
            sb.AppendLine("    } catch {}");
            sb.AppendLine("    return ''");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("try {");
            sb.AppendLine("    $instances = @(Get-CimInstance -Namespace 'root\\cimv2\\mdm\\dmmap' -ClassName 'MDM_AssignedAccess' -ErrorAction Stop)");
            sb.AppendLine("    if ($instances.Count -eq 0) { throw 'MDM_AssignedAccess returned no instances.' }");
            sb.AppendLine("    $aa = $instances[0]");
            sb.AppendLine("    $currentRaw = [string]$aa.Configuration");
            sb.AppendLine("    $currentXml = if ([string]::IsNullOrWhiteSpace($currentRaw)) { '' } else { [System.Net.WebUtility]::HtmlDecode($currentRaw) }");
            sb.AppendLine("    $currentLegacy = Get-LegacyKioskModeApp $aa");
            sb.AppendLine("    $currentState = Get-AssignedAccessState $currentXml $currentLegacy $profileId");
            sb.AppendLine();
            sb.AppendLine("    if ($mode -eq 'query') {");
            sb.AppendLine("        if ($currentState -ne 'ManagedByKioskSetup') {");
            sb.AppendLine("            $isEmpty = [string]::IsNullOrWhiteSpace($currentXml) -and [string]::IsNullOrWhiteSpace($currentLegacy)");
            sb.AppendLine("            Write-ResultJson ([PSCustomObject]@{ ok=$true; error=$null; configurationXml=$currentXml; legacyKioskModeApp=$currentLegacy; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics=('State=' + $currentState); alreadyEmpty=$isEmpty; outcomeIndeterminate=$false })");
            sb.AppendLine("            exit 0");
            sb.AppendLine("        }");
            sb.AppendLine("        $postUsers = Get-LocalUserSnapshot");
            sb.AppendLine("        $dn = Extract-DisplayName $currentXml");
            sb.AppendLine("        $res = Resolve-KioskAccount $null $postUsers $dn $false");
            sb.AppendLine("        Write-ResultJson ([PSCustomObject]@{ ok=$true; error=$null; configurationXml=$currentXml; legacyKioskModeApp=$currentLegacy; kioskAccount=$res.Account; kioskSid=$res.SID; resolvedFrom=$res.From; diagnostics=$res.Diagnostics; alreadyEmpty=$false; outcomeIndeterminate=$false })");
            sb.AppendLine("        exit 0");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    if ($mode -eq 'set') {");
            sb.AppendLine("        if ($currentState -eq 'ExternalKiosk') {");
            sb.AppendLine("            Write-ResultJson ([PSCustomObject]@{ ok=$false; error='Existing external Assigned Access configuration detected. Refusing to overwrite.'; configurationXml=$currentXml; legacyKioskModeApp=$currentLegacy; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics='ExternalKiosk'; alreadyEmpty=$false; outcomeIndeterminate=$false })");
            sb.AppendLine("            exit 0");
            sb.AppendLine("        }");
            sb.AppendLine("        $preUsers = Get-LocalUserSnapshot");
            sb.AppendLine("        $newXml = [System.IO.File]::ReadAllText($payloadPath, [System.Text.Encoding]::UTF8)");
            sb.AppendLine("        $aa.Configuration = [System.Net.WebUtility]::HtmlEncode($newXml)");
            sb.AppendLine("        Set-CimInstance -CimInstance $aa -ErrorAction Stop | Out-Null");
            sb.AppendLine("        $afterInstances = @(Get-CimInstance -Namespace 'root\\cimv2\\mdm\\dmmap' -ClassName 'MDM_AssignedAccess' -ErrorAction Stop)");
            sb.AppendLine("        if ($afterInstances.Count -eq 0) {");
            sb.AppendLine("            Write-ResultJson ([PSCustomObject]@{ ok=$false; error='MDM_AssignedAccess returned no instances after set.'; configurationXml=''; legacyKioskModeApp=''; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics='AfterSetMissing'; alreadyEmpty=$false; outcomeIndeterminate=$true })");
            sb.AppendLine("            exit 0");
            sb.AppendLine("        }");
            sb.AppendLine("        $aaAfter = $afterInstances[0]");
            sb.AppendLine("        $afterRaw = [string]$aaAfter.Configuration");
            sb.AppendLine("        $afterXml = if ([string]::IsNullOrWhiteSpace($afterRaw)) { '' } else { [System.Net.WebUtility]::HtmlDecode($afterRaw) }");
            sb.AppendLine("        $afterLegacy = Get-LegacyKioskModeApp $aaAfter");
            sb.AppendLine("        $afterState = Get-AssignedAccessState $afterXml $afterLegacy $profileId");
            sb.AppendLine("        if ($afterState -ne 'ManagedByKioskSetup') {");
            sb.AppendLine("            Write-ResultJson ([PSCustomObject]@{ ok=$false; error=('Assigned Access read-back after set returned state: ' + $afterState); configurationXml=$afterXml; legacyKioskModeApp=$afterLegacy; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics=('AfterSetState=' + $afterState); alreadyEmpty=$false; outcomeIndeterminate=$false })");
            sb.AppendLine("            exit 0");
            sb.AppendLine("        }");
            sb.AppendLine("        $postUsers = Get-LocalUserSnapshot");
            sb.AppendLine("        $dn = Extract-DisplayName $afterXml");
            sb.AppendLine("        $res = Resolve-KioskAccount $preUsers $postUsers $dn $true");
            sb.AppendLine("        Write-ResultJson ([PSCustomObject]@{ ok=$true; error=$null; configurationXml=$afterXml; legacyKioskModeApp=$afterLegacy; kioskAccount=$res.Account; kioskSid=$res.SID; resolvedFrom=$res.From; diagnostics=$res.Diagnostics; alreadyEmpty=$false; outcomeIndeterminate=$false })");
            sb.AppendLine("        exit 0");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    if ($mode -eq 'clear') {");
            sb.AppendLine("        if ($currentState -eq 'None') {");
            sb.AppendLine("            Write-ResultJson ([PSCustomObject]@{ ok=$true; error=$null; configurationXml=''; legacyKioskModeApp=''; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics='AlreadyEmpty'; alreadyEmpty=$true; outcomeIndeterminate=$false })");
            sb.AppendLine("            exit 0");
            sb.AppendLine("        }");
            sb.AppendLine("        if ($currentState -eq 'ExternalKiosk') {");
            sb.AppendLine("            Write-ResultJson ([PSCustomObject]@{ ok=$false; error='Existing external Assigned Access configuration detected. Refusing to remove.'; configurationXml=$currentXml; legacyKioskModeApp=$currentLegacy; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics='ExternalKiosk'; alreadyEmpty=$false; outcomeIndeterminate=$false })");
            sb.AppendLine("            exit 0");
            sb.AppendLine("        }");
            sb.AppendLine("        $aa.Configuration = $null");
            sb.AppendLine("        Set-CimInstance -CimInstance $aa -ErrorAction Stop | Out-Null");
            sb.AppendLine("        $afterInstances = @(Get-CimInstance -Namespace 'root\\cimv2\\mdm\\dmmap' -ClassName 'MDM_AssignedAccess' -ErrorAction Stop)");
            sb.AppendLine("        if ($afterInstances.Count -eq 0) {");
            sb.AppendLine("            Write-ResultJson ([PSCustomObject]@{ ok=$false; error='MDM_AssignedAccess returned no instances after clear.'; configurationXml=''; legacyKioskModeApp=''; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics='AfterClearMissing'; alreadyEmpty=$false; outcomeIndeterminate=$true })");
            sb.AppendLine("            exit 0");
            sb.AppendLine("        }");
            sb.AppendLine("        $aaAfter = $afterInstances[0]");
            sb.AppendLine("        $afterRaw = [string]$aaAfter.Configuration");
            sb.AppendLine("        $afterXml = if ([string]::IsNullOrWhiteSpace($afterRaw)) { '' } else { [System.Net.WebUtility]::HtmlDecode($afterRaw) }");
            sb.AppendLine("        $afterLegacy = Get-LegacyKioskModeApp $aaAfter");
            sb.AppendLine("        $afterEmpty = [string]::IsNullOrWhiteSpace($afterXml) -and [string]::IsNullOrWhiteSpace($afterLegacy)");
            sb.AppendLine("        Write-ResultJson ([PSCustomObject]@{ ok=$afterEmpty; error=$(if ($afterEmpty) { $null } else { 'Assigned Access read-back after clear is not empty.' }); configurationXml=$afterXml; legacyKioskModeApp=$afterLegacy; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics=('AfterClearEmpty=' + $afterEmpty); alreadyEmpty=$false; outcomeIndeterminate=$false })");
            sb.AppendLine("        exit 0");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    throw ('Unknown bridge mode: ' + $mode)");
            sb.AppendLine("} catch {");
            sb.AppendLine("    $errDetail = $_.Exception.ToString()");
            sb.AppendLine("    if ($null -ne $_.InvocationInfo) { $errDetail += (' | Line=' + $_.InvocationInfo.ScriptLineNumber + ', Col=' + $_.InvocationInfo.OffsetInLine) }");
            sb.AppendLine("    if (-not [string]::IsNullOrWhiteSpace([string]$_.ScriptStackTrace)) { $errDetail += (' | Stack=' + $_.ScriptStackTrace) }");
            sb.AppendLine("    Write-ResultJson ([PSCustomObject]@{ ok=$false; error=$errDetail; configurationXml=''; legacyKioskModeApp=''; kioskAccount=$null; kioskSid=$null; resolvedFrom=$null; diagnostics=$null; alreadyEmpty=$false; outcomeIndeterminate=$false })");
            sb.AppendLine("    exit 1");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void ApplyAdminAndSystemOnlyAcl(string directoryPath)
        {
            DirectorySecurity ds = new DirectorySecurity();
            ds.SetAccessRuleProtection(true, false);

            SecurityIdentifier systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            SecurityIdentifier adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            FileSystemAccessRule systemRule = new FileSystemAccessRule(
                systemSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow);

            FileSystemAccessRule adminsRule = new FileSystemAccessRule(
                adminsSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow);

            ds.AddAccessRule(systemRule);
            ds.AddAccessRule(adminsRule);
            Directory.SetAccessControl(directoryPath, ds);
        }

        public static void PrepareKioskDirectoryAcl(string directoryPath)
        {
            LauncherManager.EnsurePathIsNotReparsePoint(directoryPath, "Kiosk 根目錄");
            Directory.CreateDirectory(directoryPath);
            LauncherManager.EnsurePathIsNotReparsePoint(directoryPath, "Kiosk 根目錄");

            DirectorySecurity ds = new DirectorySecurity();
            ds.SetAccessRuleProtection(true, false);

            SecurityIdentifier systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            SecurityIdentifier adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            SecurityIdentifier usersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

            ds.AddAccessRule(new FileSystemAccessRule(
                systemSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            ds.AddAccessRule(new FileSystemAccessRule(
                adminsSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            ds.AddAccessRule(new FileSystemAccessRule(
                usersSid,
                FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            Directory.SetAccessControl(directoryPath, ds);
        }

        private static void TryDeleteEmptyDirectory(string dir)
        {
            if (Directory.Exists(dir) &&
                Directory.GetFileSystemEntries(dir).Length == 0)
            {
                Directory.Delete(dir, false);
            }
        }

        private static string EscapePsSingleQuoted(string value)
        {
            return (value ?? string.Empty).Replace("'", "''");
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                return val.ToString();
            }
            return null;
        }

        private static bool GetBool(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                if (val is bool)
                {
                    return (bool)val;
                }
                bool b;
                if (bool.TryParse(val.ToString(), out b))
                {
                    return b;
                }
            }
            return false;
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public override Encoding Encoding
            {
                get { return Encoding.UTF8; }
            }
        }
    }
}

using System;
using System.Collections.Generic;

namespace KioskSetup
{
    public sealed class WhitelistSummary
    {
        public string RequiredHomepageRule { get; set; }
        public List<string> DerivedRules { get; set; }
        public List<string> ManualRules { get; set; }
        public List<string> FinalMergedRules { get; set; }
        public int Count { get; set; }
        public int MaxLimit { get; set; }
        public bool ExceedsLimit { get; set; }
        public List<string> InvalidRules { get; set; }
        public bool HasInvalidRules
        {
            get { return InvalidRules != null && InvalidRules.Count > 0; }
        }
        public string ValidationError { get; set; }

        public WhitelistSummary()
        {
            DerivedRules = new List<string>();
            ManualRules = new List<string>();
            FinalMergedRules = new List<string>();
            InvalidRules = new List<string>();
            MaxLimit = KioskEdgePolicy.MaxUrlListEntries;
        }
    }

    /// <summary>
    /// Computes the three-tier Edge URLAllowlist:
    /// 1) Required local homepage File URI (fixed)
    /// 2) Homepage-derived rules (recomputed from template entries or teacher-confirmed custom HTML rules)
    /// 3) Extra manual rules (independent from homepage entries; deleting an entry never removes manual rules)
    /// Checks Microsoft Edge's 1000-entry limit without silently dropping excess rules.
    /// </summary>
    public static class WhitelistManager
    {
        public static WhitelistSummary BuildSummary(string kioskDirectory, KioskSettings settings)
        {
            WhitelistSummary summary = new WhitelistSummary();
            summary.MaxLimit = KioskEdgePolicy.MaxUrlListEntries;

            string requiredUri = KioskAccess.GetHomepageFileUri(
                string.IsNullOrWhiteSpace(kioskDirectory)
                    ? KioskAccess.GetDefaultKioskDirectory()
                    : kioskDirectory);
            summary.RequiredHomepageRule = requiredUri;

            // 1. Recompute derived rules from current homepage mode.
            HashSet<string> seenDerived = new HashSet<string>(StringComparer.Ordinal);
            if (settings != null)
            {
                if (string.Equals(settings.HomepageMode, KioskSettings.ModeCustomHtml, StringComparison.OrdinalIgnoreCase))
                {
                    if (settings.CustomHtmlConfirmedRules != null)
                    {
                        for (int i = 0; i < settings.CustomHtmlConfirmedRules.Count; i++)
                        {
                            string rule = (settings.CustomHtmlConfirmedRules[i] ?? string.Empty).Trim();
                            if (rule.Length > 0 && seenDerived.Add(rule))
                            {
                                summary.DerivedRules.Add(rule);
                            }
                        }
                    }
                }
                else
                {
                    if (settings.Entries != null)
                    {
                        for (int i = 0; i < settings.Entries.Count; i++)
                        {
                            LauncherEntry entry = settings.Entries[i];
                            if (entry == null || !LauncherManager.IsSafeHttpUrl(entry.Url))
                            {
                                continue;
                            }
                            string derived = LauncherManager.DeriveHostFilter(entry.Url);
                            if (!string.IsNullOrEmpty(derived) && seenDerived.Add(derived))
                            {
                                summary.DerivedRules.Add(derived);
                            }
                        }
                    }
                }
            }

            // 2. Manual rules (kept independent of derived rules).
            HashSet<string> seenManual = new HashSet<string>(StringComparer.Ordinal);
            if (settings != null && settings.ManualAllowlist != null)
            {
                for (int i = 0; i < settings.ManualAllowlist.Count; i++)
                {
                    string rule = (settings.ManualAllowlist[i] ?? string.Empty).Trim();
                    if (rule.Length > 0 && seenManual.Add(rule))
                    {
                        summary.ManualRules.Add(rule);
                    }
                }
            }

            // 3. Merge & deduplicate while keeping required homepage URI first.
            HashSet<string> seenMerged = new HashSet<string>(StringComparer.Ordinal);
            if (seenMerged.Add(requiredUri))
            {
                summary.FinalMergedRules.Add(requiredUri);
            }
            for (int i = 0; i < summary.DerivedRules.Count; i++)
            {
                if (seenMerged.Add(summary.DerivedRules[i]))
                {
                    summary.FinalMergedRules.Add(summary.DerivedRules[i]);
                }
            }
            for (int i = 0; i < summary.ManualRules.Count; i++)
            {
                if (seenMerged.Add(summary.ManualRules[i]))
                {
                    summary.FinalMergedRules.Add(summary.ManualRules[i]);
                }
            }

            summary.Count = summary.FinalMergedRules.Count;
            summary.ExceedsLimit = summary.Count > summary.MaxLimit;

            List<string> invalidDetails = new List<string>();
            for (int i = 0; i < summary.FinalMergedRules.Count; i++)
            {
                string rule = summary.FinalMergedRules[i];
                string syntaxErr;
                if (!TryValidateRule(rule, out syntaxErr))
                {
                    summary.InvalidRules.Add(rule);
                    if (invalidDetails.Count < 5)
                    {
                        invalidDetails.Add("• " + syntaxErr);
                    }
                }
            }

            if (summary.ExceedsLimit)
            {
                summary.ValidationError = string.Format(
                    "白名單合併後共有 {0} 筆，已超過 Microsoft Edge 單一清單上限 {1} 筆。請先精簡規則（本工具不會默默丟棄超額規則）。",
                    summary.Count,
                    summary.MaxLimit);
            }
            else if (summary.HasInvalidRules)
            {
                string extra = summary.InvalidRules.Count > invalidDetails.Count
                    ? string.Format("\n（其餘尚有 {0} 筆無效規則）", summary.InvalidRules.Count - invalidDetails.Count)
                    : string.Empty;
                summary.ValidationError = string.Format(
                    "白名單包含 {0} 筆明顯無效的規則，請修正後再套用：\n{1}{2}",
                    summary.InvalidRules.Count,
                    string.Join("\n", invalidDetails.ToArray()),
                    extra);
            }
            return summary;
        }

        /// <summary>
        /// Low-cost syntax check that intercepts obviously invalid Edge URL filter inputs
        /// (e.g. bare "https://" with no host, empty host, whitespace inside rule, or invalid port)
        /// while preserving valid scheme-less, leading-dot, path, query, and required file:/// rules.
        /// Does not implement a full Edge URL filter parser.
        /// </summary>
        public static bool TryValidateRule(string rule, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(rule))
            {
                error = "規則不可為空白。";
                return false;
            }

            string trimmed = rule.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsWhiteSpace(trimmed[i]))
                {
                    error = "規則不可包含空白字元：" + trimmed;
                    return false;
                }
            }

            if (trimmed == "*")
            {
                return true;
            }

            string rest = trimmed;
            int firstDelimIdx = trimmed.IndexOfAny(new char[] { '/', '?', '@', '#' });
            int schemeIdx = trimmed.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx >= 0 && (firstDelimIdx < 0 || schemeIdx < firstDelimIdx))
            {
                string scheme = trimmed.Substring(0, schemeIdx);
                if (scheme.Length == 0)
                {
                    error = "缺少通訊協定名稱（例如 https://）：" + trimmed;
                    return false;
                }
                for (int i = 0; i < scheme.Length; i++)
                {
                    char c = scheme[i];
                    bool ok = (i == 0)
                        ? char.IsLetter(c)
                        : (char.IsLetterOrDigit(c) || c == '+' || c == '-' || c == '.');
                    if (!ok)
                    {
                        error = "無效的通訊協定格式：" + trimmed;
                        return false;
                    }
                }

                rest = trimmed.Substring(schemeIdx + 3);
                if (rest.Length == 0)
                {
                    error = "缺少主機名稱或目標路徑：" + trimmed;
                    return false;
                }

                if (string.Equals(scheme, "file", StringComparison.OrdinalIgnoreCase))
                {
                    string fileBody = rest.TrimStart('/');
                    if (fileBody.Length == 0)
                    {
                        error = "無效的本機檔案 URI（缺少路徑）：" + trimmed;
                        return false;
                    }
                    return true;
                }
            }
            else if (trimmed.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 6)
            {
                return true;
            }

            int delimIdx = rest.IndexOfAny(new char[] { '/', '?', '@', '#' });
            string authority = delimIdx >= 0 ? rest.Substring(0, delimIdx) : rest;
            if (authority.Length == 0)
            {
                error = "缺少主機名稱：" + trimmed;
                return false;
            }

            if (authority.StartsWith(".", StringComparison.Ordinal))
            {
                authority = authority.Substring(1);
                if (authority.Length == 0)
                {
                    error = "前置點後方缺少主機名稱：" + trimmed;
                    return false;
                }
            }

            string host;
            string portPart = null;
            if (authority.StartsWith("[", StringComparison.Ordinal))
            {
                int closeBracket = authority.IndexOf(']');
                if (closeBracket <= 1)
                {
                    error = "無效的 IPv6 主機格式：" + trimmed;
                    return false;
                }
                host = authority.Substring(0, closeBracket + 1);
                string afterBracket = authority.Substring(closeBracket + 1);
                if (afterBracket.Length > 0)
                {
                    if (!afterBracket.StartsWith(":", StringComparison.Ordinal))
                    {
                        error = "無效的主機或連接埠格式：" + trimmed;
                        return false;
                    }
                    portPart = afterBracket.Substring(1);
                }
            }
            else
            {
                int colonIdx = authority.IndexOf(':');
                if (colonIdx >= 0)
                {
                    host = authority.Substring(0, colonIdx);
                    portPart = authority.Substring(colonIdx + 1);
                }
                else
                {
                    host = authority;
                }
            }

            if (string.IsNullOrEmpty(host) || host == ".")
            {
                error = "缺少主機名稱：" + trimmed;
                return false;
            }

            if (portPart != null && portPart != "*")
            {
                if (portPart.Length == 0)
                {
                    error = "無效的連接埠（須為 1–65535）：" + trimmed;
                    return false;
                }
                for (int i = 0; i < portPart.Length; i++)
                {
                    if (!char.IsDigit(portPart[i]))
                    {
                        error = "無效的連接埠（須為 1–65535）：" + trimmed;
                        return false;
                    }
                }
                int port;
                if (!int.TryParse(portPart, out port) || port < 1 || port > 65535)
                {
                    error = "無效的連接埠（須為 1–65535）：" + trimmed;
                    return false;
                }
            }

            return true;
        }

        public static string[][] GetRuleExamples(string requiredHomepageUri)
        {
            return new string[][]
            {
                new string[] { "https://edu.tw", "HTTPS 的 edu.tw 及其所有子網域" },
                new string[] { "edu.tw", "不限定 http/https 的 edu.tw 及其所有子網域" },
                new string[] { "https://.www.example.com", "前置點：精確指定 www.example.com 主機，不含子網域" },
                new string[] { "https://example.com/library/", "指定站點的路徑前綴（依 Edge URL filter 規格）" },
                new string[] { requiredHomepageUri, "必要本機首頁 File URI（自動依實際系統磁碟推導）" }
            };
        }
    }
}

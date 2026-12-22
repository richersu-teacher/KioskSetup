using System;
using System.Collections.Generic;

namespace KioskSetup
{
    public sealed class WhitelistSummary
    {
        public string HomepageMode { get; set; }
        public string RequiredHomepageRule { get; set; }
        public List<string> DerivedRules { get; set; }
        public List<string> ManualRules { get; set; }
        public List<string> ExternalMergedRules { get; set; }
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
            HomepageMode = KioskSettings.ModeTemplate;
            DerivedRules = new List<string>();
            ManualRules = new List<string>();
            ExternalMergedRules = new List<string>();
            FinalMergedRules = new List<string>();
            InvalidRules = new List<string>();
            MaxLimit = KioskEdgePolicy.MaxUrlListEntries;
        }

        public string GetRuleSourceLabel(string rule)
        {
            if (string.IsNullOrEmpty(rule))
            {
                return string.Empty;
            }

            List<string> sources = new List<string>();
            if (string.Equals(rule, RequiredHomepageRule, StringComparison.Ordinal))
            {
                sources.Add(KioskSettings.IsWebsiteMode(HomepageMode)
                    ? "必要本機（網站目錄）"
                    : "必要本機（首頁檔案）");
            }
            if (ContainsOrdinal(DerivedRules, rule))
            {
                sources.Add("首頁自動");
            }
            if (ContainsOrdinal(ManualRules, rule))
            {
                sources.Add("手動");
            }
            return sources.Count == 0 ? string.Empty : string.Join("＋", sources.ToArray());
        }

        private static bool ContainsOrdinal(List<string> list, string target)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], target, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }

    public sealed class WhitelistTxtImportResult
    {
        public int AddedCount { get; set; }
        public int DuplicateCount { get; set; }
        public int InvalidCount { get; set; }
        public List<string> AddedRules { get; set; }
        public List<string> InvalidLineDetails { get; set; }

        public WhitelistTxtImportResult()
        {
            AddedRules = new List<string>();
            InvalidLineDetails = new List<string>();
        }
    }

    /// <summary>
    /// Computes the three-tier Edge URLAllowlist:
    /// 1) Required local homepage/website File URI (derived strictly from official root + valid mode)
    /// 2) Homepage-derived rules (recomputed from template entries or teacher-confirmed custom HTML / website entry rules)
    /// 3) Extra manual rules (independent from homepage entries; deleting an entry or switching modes never removes manual rules)
    /// Enforces explicit HTTP/HTTPS validation on all external sources (derived, manual, TXT, JSON) and Microsoft Edge's 1000-entry limit.
    /// </summary>
    public static class WhitelistManager
    {
        public static WhitelistSummary BuildSummary(string kioskDirectory, KioskSettings settings)
        {
            WhitelistSummary summary = new WhitelistSummary();
            summary.MaxLimit = KioskEdgePolicy.MaxUrlListEntries;

            string effectiveDir = string.IsNullOrWhiteSpace(kioskDirectory)
                ? KioskAccess.GetDefaultKioskDirectory()
                : kioskDirectory;
            string mode;
            if (settings == null)
            {
                mode = KioskSettings.ModeTemplate;
            }
            else if (!KioskSettings.TryParseHomepageMode(settings.HomepageMode, out mode))
            {
                summary.HomepageMode = settings.HomepageMode ?? string.Empty;
                summary.InvalidRules.Add(settings.HomepageMode ?? "<null>");
                summary.ValidationError = "首頁模式無效，無法推導必要本機白名單規則。";
                return summary;
            }
            summary.HomepageMode = mode;

            string requiredRule = KioskAccess.GetRequiredAllowlistRule(effectiveDir, mode);
            summary.RequiredHomepageRule = requiredRule;

            // 1. Recompute derived rules from current homepage mode.
            //    Template: Entries; CustomHtml & WebsiteDirectory: teacher-confirmed entry links (CustomHtmlConfirmedRules).
            //    Preserve null/blank raw entries as invalid so JSON [null] is surfaced rather than silently dropped.
            List<string> invalidDetails = new List<string>();
            HashSet<string> seenInvalid = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> seenDerived = new HashSet<string>(StringComparer.Ordinal);
            if (settings != null)
            {
                if (KioskSettings.IsCustomHtmlMode(mode) || KioskSettings.IsWebsiteMode(mode))
                {
                    if (settings.CustomHtmlConfirmedRules != null)
                    {
                        for (int i = 0; i < settings.CustomHtmlConfirmedRules.Count; i++)
                        {
                            string raw = settings.CustomHtmlConfirmedRules[i];
                            if (raw == null)
                            {
                                if (seenInvalid.Add("<null>"))
                                {
                                    summary.InvalidRules.Add("<null>");
                                    if (invalidDetails.Count < 5)
                                    {
                                        invalidDetails.Add("• 衍生白名單包含 null 項目（請於清單中移除或修正 settings.json）");
                                    }
                                }
                                continue;
                            }
                            string rule = raw.Trim();
                            if (rule.Length == 0)
                            {
                                if (seenInvalid.Add("<empty>"))
                                {
                                    summary.InvalidRules.Add("<empty>");
                                    if (invalidDetails.Count < 5)
                                    {
                                        invalidDetails.Add("• 衍生白名單包含空白項目（請於清單中移除或修正 settings.json）");
                                    }
                                }
                                continue;
                            }
                            if (seenDerived.Add(rule))
                            {
                                summary.DerivedRules.Add(rule);
                            }
                        }
                    }
                }
                else if (KioskSettings.IsTemplateMode(mode))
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

            // 2. Manual rules (kept independent of derived rules; preserve null/blank from JSON as invalid).
            HashSet<string> seenManual = new HashSet<string>(StringComparer.Ordinal);
            if (settings != null && settings.ManualAllowlist != null)
            {
                for (int i = 0; i < settings.ManualAllowlist.Count; i++)
                {
                    string raw = settings.ManualAllowlist[i];
                    if (raw == null)
                    {
                        if (seenInvalid.Add("<manual-null>"))
                        {
                            summary.InvalidRules.Add("<null>");
                            if (invalidDetails.Count < 5)
                            {
                                invalidDetails.Add("• 手動白名單包含 null 項目（請於手動白名單中移除或修正 settings.json）");
                            }
                        }
                        continue;
                    }
                    string rule = raw.Trim();
                    if (rule.Length == 0)
                    {
                        if (seenInvalid.Add("<manual-empty>"))
                        {
                            summary.InvalidRules.Add("<empty>");
                            if (invalidDetails.Count < 5)
                            {
                                invalidDetails.Add("• 手動白名單包含空白項目（請於手動白名單中移除或修正 settings.json）");
                            }
                        }
                        continue;
                    }
                    if (seenManual.Add(rule))
                    {
                        summary.ManualRules.Add(rule);
                    }
                }
            }

            // 3. Validate required local rule + ALL external (derived & manual) rules BEFORE deduplicating against requiredRule,
            //    so an injected file: rule in manual/derived is ALWAYS caught even if identical to requiredRule!
            string reqErr;
            if (!TryValidateRequiredLocalRule(requiredRule, out reqErr))
            {
                summary.InvalidRules.Add(requiredRule ?? string.Empty);
                invalidDetails.Add("• " + reqErr);
            }

            HashSet<string> seenExternal = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < summary.DerivedRules.Count; i++)
            {
                string rule = summary.DerivedRules[i];
                string syntaxErr;
                if (!TryValidateExternalRule(rule, out syntaxErr))
                {
                    if (seenInvalid.Add(rule))
                    {
                        summary.InvalidRules.Add(rule);
                        if (invalidDetails.Count < 5)
                        {
                            invalidDetails.Add("• " + syntaxErr);
                        }
                    }
                }
                if (seenExternal.Add(rule))
                {
                    summary.ExternalMergedRules.Add(rule);
                }
            }
            for (int i = 0; i < summary.ManualRules.Count; i++)
            {
                string rule = summary.ManualRules[i];
                string syntaxErr;
                if (!TryValidateExternalRule(rule, out syntaxErr))
                {
                    if (seenInvalid.Add(rule))
                    {
                        summary.InvalidRules.Add(rule);
                        if (invalidDetails.Count < 5)
                        {
                            invalidDetails.Add("• " + syntaxErr);
                        }
                    }
                }
                if (seenExternal.Add(rule))
                {
                    summary.ExternalMergedRules.Add(rule);
                }
            }

            // 4. Merge & deduplicate while keeping required homepage rule first.
            HashSet<string> seenMerged = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(requiredRule) && seenMerged.Add(requiredRule))
            {
                summary.FinalMergedRules.Add(requiredRule);
            }
            for (int i = 0; i < summary.ExternalMergedRules.Count; i++)
            {
                if (seenMerged.Add(summary.ExternalMergedRules[i]))
                {
                    summary.FinalMergedRules.Add(summary.ExternalMergedRules[i]);
                }
            }

            summary.Count = summary.FinalMergedRules.Count;
            summary.ExceedsLimit = summary.Count > summary.MaxLimit;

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
                    "白名單包含 {0} 筆不合規的外部規則（手動、TXT 與衍生規則僅允許明確的 http:// 或 https://，不可包含無協定網域、* 或 file:），請修正後再套用：\n{1}{2}",
                    summary.InvalidRules.Count,
                    string.Join("\n", invalidDetails.ToArray()),
                    extra);
            }
            return summary;
        }

        public static WhitelistTxtImportResult ParseManualRulesFromTxtLines(
            IEnumerable<string> rawLines,
            IList<string> existingManualRules)
        {
            WhitelistTxtImportResult result = new WhitelistTxtImportResult();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            if (existingManualRules != null)
            {
                for (int i = 0; i < existingManualRules.Count; i++)
                {
                    string existing = (existingManualRules[i] ?? string.Empty).Trim();
                    if (existing.Length > 0)
                    {
                        seen.Add(existing);
                    }
                }
            }

            if (rawLines == null)
            {
                return result;
            }

            int lineNo = 0;
            foreach (string raw in rawLines)
            {
                lineNo++;
                string trimmed = (raw ?? string.Empty).Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                string err;
                if (!TryValidateExternalRule(trimmed, out err))
                {
                    result.InvalidCount++;
                    result.InvalidLineDetails.Add(string.Format("第 {0} 行：{1}", lineNo, err));
                    continue;
                }

                if (!seen.Add(trimmed))
                {
                    result.DuplicateCount++;
                    continue;
                }

                result.AddedCount++;
                result.AddedRules.Add(trimmed);
            }

            return result;
        }

        /// <summary>
        /// Validates the program-derived required local homepage/website rule (file:///...).
        /// External callers must NOT use this for user-supplied rules.
        /// </summary>
        public static bool TryValidateRequiredLocalRule(string rule, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(rule))
            {
                error = "必要本機規則不可為空白。";
                return false;
            }
            string trimmed = rule.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsWhiteSpace(trimmed[i]))
                {
                    error = "必要本機規則不可包含空白字元：" + trimmed;
                    return false;
                }
            }
            if (!trimmed.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            {
                error = "必要本機規則必須以 file:/// 開頭：" + trimmed;
                return false;
            }
            if (trimmed.IndexOf('*') >= 0)
            {
                error = "必要本機規則不可包含萬用字元 *：" + trimmed;
                return false;
            }
            string body = trimmed.Substring("file:///".Length);
            if (body.Length == 0)
            {
                error = "無效的本機檔案 URI（缺少路徑）：" + trimmed;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Strict syntax check for all external rules (manual, TXT, derived, JSON, caller-supplied):
        /// accepts ONLY explicit http:// or https:// Edge URL filter rules (preserving leading dot,
        /// path, query, port, and case sensitivity). Rejects scheme-less domains, file:, *, https://*,
        /// about:, ftp:, and any other unapproved schemes or wildcards.
        /// </summary>
        public static bool TryValidateExternalRule(string rule, out string error)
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
                error = "不允許萬用字元 *，請填寫明確的 http:// 或 https:// 規則：" + trimmed;
                return false;
            }

            int firstDelimIdx = trimmed.IndexOfAny(new char[] { '/', '?', '@', '#' });
            int schemeIdx = trimmed.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx < 0 || (firstDelimIdx >= 0 && schemeIdx > firstDelimIdx))
            {
                error = "外部規則必須包含明確的 http:// 或 https:// 通訊協定（不允許無協定網域或 about: 等格式）：" + trimmed;
                return false;
            }

            string scheme = trimmed.Substring(0, schemeIdx);
            if (!string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                error = "外部規則僅允許 http:// 或 https://（不允許 " + scheme + "://）：" + trimmed;
                return false;
            }

            string rest = trimmed.Substring(schemeIdx + 3);
            if (rest.Length == 0)
            {
                error = "缺少主機名稱：" + trimmed;
                return false;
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
                if (authority.Length == 0 || authority.StartsWith(".", StringComparison.Ordinal))
                {
                    error = "前置點後方缺少有效主機名稱：" + trimmed;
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

            if (string.IsNullOrEmpty(host) || host == "." || host.IndexOf('*') >= 0 || host.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                error = "無效或含萬用字元的主機名稱：" + trimmed;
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

        public static bool TryValidateRule(string rule, out string error)
        {
            return TryValidateExternalRule(rule, out error);
        }

        public static string[][] GetRuleExamples(string requiredHomepageUri)
        {
            return GetRuleExamples(requiredHomepageUri, KioskAccess.GetWebsiteDirectoryUri(KioskAccess.GetDefaultKioskDirectory()));
        }

        public static string[][] GetRuleExamples(string websiteIndexUri, string websiteDirectoryUri)
        {
            return new string[][]
            {
                new string[] { "https://edu.tw", "HTTPS 的 edu.tw 及其所有子網域（手動／TXT 可填寫）" },
                new string[] { "http://library.school.edu.tw", "HTTP 的指定站台及其子網域（僅限確實使用 HTTP 的校內站台）" },
                new string[] { "https://.www.example.com", "前置點：精確指定 www.example.com 主機，不含子網域" },
                new string[] { "https://example.com/library/", "指定站點的路徑前綴（保留原有路徑與大小寫，依 Edge URL filter 規格）" },
                new string[] { websiteIndexUri, "【系統自動管理，勿手動填寫】單一首頁必要本機規則（內建範本／自訂 HTML 自動加入）" },
                new string[] { websiteDirectoryUri, "【系統自動管理，勿手動填寫】完整本地網站必要目錄規則（尾斜線放行 website 內子頁、PDF 與 MP4，不加 *）" }
            };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace KioskSetup
{
    public sealed class HtmlImportAnalysis
    {
        public string SourcePath { get; set; }
        public List<string> DiscoveredUrls { get; set; }
        public List<string> DerivedAllowRules { get; set; }
        public List<string> ResourceWarnings { get; set; }

        public HtmlImportAnalysis()
        {
            DiscoveredUrls = new List<string>();
            DerivedAllowRules = new List<string>();
            ResourceWarnings = new List<string>();
        }
    }

    /// <summary>
    /// Built-in self-contained Launcher HTML generator, image Data-URI encoder,
    /// verbatim custom HTML importer with static link extraction &amp; resource warnings,
    /// and embedded AI prompt guide TXT reader.
    /// </summary>
    public static class LauncherManager
    {
        public const string TemplateResourceName = "KioskSetup.Resources.LauncherTemplate.html";
        public const string AiPromptResourceName = "KioskSetup.Resources.AI首頁生成規範.txt";

        private static readonly string[] BuiltInIconKeys = new string[]
        {
            "book", "school", "globe", "laptop", "star", "compass", "news", "video"
        };

        private static readonly string[] BuiltInColorKeys = new string[]
        {
            "blue", "green", "purple", "orange", "pink", "teal"
        };

        public static string[] GetIconKeys()
        {
            return (string[])BuiltInIconKeys.Clone();
        }

        public static string GetIconDisplayName(string key)
        {
            switch ((key ?? string.Empty).ToLowerInvariant())
            {
                case "school": return "校園 / 機構";
                case "globe": return "全球資訊網";
                case "laptop": return "數位學習";
                case "star": return "精選推薦";
                case "compass": return "探索查詢";
                case "news": return "公告閱讀";
                case "video": return "影音資源";
                default: return "圖書閱讀";
            }
        }

        public static string[] GetColorKeys()
        {
            return (string[])BuiltInColorKeys.Clone();
        }

        public static string GetColorDisplayName(string key)
        {
            switch ((key ?? string.Empty).ToLowerInvariant())
            {
                case "green": return "森林綠";
                case "purple": return "葡萄紫";
                case "orange": return "暖陽橘";
                case "pink": return "玫瑰粉";
                case "teal": return "青玉綠";
                default: return "海天藍";
            }
        }

        public static int GetDefaultColumnCount(int entryCount)
        {
            if (entryCount <= 1) return 1;
            if (entryCount <= 4) return 2;
            if (entryCount <= 9) return 3;
            return 4;
        }

        public static string GetEmbeddedAiPromptText()
        {
            string text = ReadEmbeddedText(AiPromptResourceName);
            if (!string.IsNullOrEmpty(text))
            {
                return text.Trim();
            }
            return "請生成適合 Microsoft Edge Kiosk Public Browsing 的自包含 index.html。";
        }

        public static string GetEmbeddedTemplateHtml()
        {
            string text = ReadEmbeddedText(TemplateResourceName);
            if (string.IsNullOrEmpty(text))
            {
                throw new InvalidOperationException("找不到內嵌範本資源：" + TemplateResourceName);
            }
            return text;
        }

        private static string ReadEmbeddedText(string resourceName)
        {
            Assembly asm = typeof(LauncherManager).Assembly;
            using (Stream stream = asm.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    return null;
                }
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        public static string EncodeImageFileToDataUri(string imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            {
                throw new FileNotFoundException("找不到圖片檔案。", imagePath);
            }

            byte[] bytes = File.ReadAllBytes(imagePath);
            string ext = (Path.GetExtension(imagePath) ?? string.Empty).ToLowerInvariant();
            string mime;
            switch (ext)
            {
                case ".png": mime = "image/png"; break;
                case ".jpg":
                case ".jpeg": mime = "image/jpeg"; break;
                case ".gif": mime = "image/gif"; break;
                case ".webp": mime = "image/webp"; break;
                case ".svg": mime = "image/svg+xml"; break;
                case ".bmp": mime = "image/bmp"; break;
                default:
                    throw new ArgumentException("不支援的圖片格式：" + ext + "（支援 png、jpg、gif、webp、svg、bmp）");
            }

            return "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
        }

        public static bool IsSafeHttpUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri))
            {
                return false;
            }
            return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        }

        public static string GenerateTemplateHtml(KioskSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException("settings");
            }

            string template = GetEmbeddedTemplateHtml();
            string title = string.IsNullOrWhiteSpace(settings.Title) ? "圖書館學習資源" : settings.Title.Trim();
            string subtitle = (settings.Subtitle ?? string.Empty).Trim();
            string footer = (settings.FooterText ?? string.Empty).Trim();

            string bodyBgStyle = string.Empty;
            if (IsSafeImageDataUri(settings.BackgroundImageDataUri))
            {
                bodyBgStyle = string.Format(
                    "background-image: linear-gradient(rgba(255,255,255,0.22), rgba(255,255,255,0.22)), url('{0}'); " +
                    "background-size: cover; background-position: center; background-attachment: fixed;",
                    EscapeCssSingleQuotedUrl(settings.BackgroundImageDataUri));
            }
            else
            {
                bodyBgStyle = "background-image: radial-gradient(circle at top left, #f7fbff 0%, #e7eef6 100%);";
            }

            bool hasLogo = IsSafeImageDataUri(settings.LogoImageDataUri);
            string logoHtml = hasLogo
                ? string.Format("<img class=\"logo\" src=\"{0}\" alt=\"Logo\">", WebUtility.HtmlEncode(settings.LogoImageDataUri))
                : string.Empty;

            string subtitleHtml = subtitle.Length > 0
                ? string.Format("<p class=\"subtitle\">{0}</p>", WebUtility.HtmlEncode(subtitle))
                : string.Empty;

            string footerHtml = footer.Length > 0
                ? string.Format("<footer>{0}</footer>", WebUtility.HtmlEncode(footer))
                : string.Empty;

            List<LauncherEntry> validEntries = new List<LauncherEntry>();
            if (settings.Entries != null)
            {
                for (int i = 0; i < settings.Entries.Count; i++)
                {
                    LauncherEntry e = settings.Entries[i];
                    if (e != null && !string.IsNullOrWhiteSpace(e.Name) && IsSafeHttpUrl(e.Url))
                    {
                        validEntries.Add(e);
                    }
                }
            }

            StringBuilder gridSb = new StringBuilder();
            if (validEntries.Count == 0)
            {
                gridSb.AppendLine("<div class=\"empty-tip\">尚未設定任何有效的 HTTP/HTTPS 網站入口，請於 KioskSetup「首頁設計」新增入口後重新產生。</div>");
            }
            else
            {
                int cols = GetDefaultColumnCount(validEntries.Count);
                gridSb.AppendLine(string.Format("<div class=\"grid-container cols-{0}\">", cols));
                for (int i = 0; i < validEntries.Count; i++)
                {
                    LauncherEntry entry = validEntries[i];
                    string colorClass = NormalizeColorKey(entry.ColorKey);
                    string iconHtml = IsSafeImageDataUri(entry.IconImageDataUri)
                        ? string.Format("<img src=\"{0}\" alt=\"\">", WebUtility.HtmlEncode(entry.IconImageDataUri))
                        : GetBuiltInSvgIcon(entry.IconKey);

                    gridSb.AppendLine(string.Format(
                        "  <a class=\"card theme-{0}\" href=\"{1}\" target=\"_blank\" rel=\"noopener\">",
                        colorClass,
                        WebUtility.HtmlEncode(entry.Url.Trim())));
                    gridSb.AppendLine(string.Format("    <div class=\"icon-circle\">{0}</div>", iconHtml));
                    gridSb.AppendLine(string.Format("    <h2 class=\"card-title\">{0}</h2>", WebUtility.HtmlEncode(entry.Name.Trim())));
                    gridSb.AppendLine("  </a>");
                }
                gridSb.AppendLine("</div>");
            }

            return template
                .Replace("{{PAGE_TITLE}}", WebUtility.HtmlEncode(title))
                .Replace("{{BODY_BG_STYLE}}", bodyBgStyle)
                .Replace("{{HEADER_LOGO_CLASS}}", hasLogo ? " has-logo" : string.Empty)
                .Replace("{{LOGO_HTML}}", logoHtml)
                .Replace("{{HEADER_TITLE}}", WebUtility.HtmlEncode(title))
                .Replace("{{SUBTITLE_HTML}}", subtitleHtml)
                .Replace("{{GRID_HTML}}", gridSb.ToString().TrimEnd())
                .Replace("{{FOOTER_HTML}}", footerHtml);
        }

        public static void WriteTemplateHomepage(string kioskDirectory, KioskSettings settings)
        {
            Directory.CreateDirectory(kioskDirectory);
            string html = GenerateTemplateHtml(settings);
            string indexPath = Path.Combine(kioskDirectory, "index.html");
            File.WriteAllText(indexPath, html, new UTF8Encoding(false));
        }

        public static void CopyCustomHtmlVerbatim(string sourceHtmlPath, string kioskDirectory)
        {
            if (string.IsNullOrWhiteSpace(sourceHtmlPath) || !File.Exists(sourceHtmlPath))
            {
                throw new FileNotFoundException("找不到要匯入的 HTML 檔案。", sourceHtmlPath);
            }
            Directory.CreateDirectory(kioskDirectory);
            string destPath = Path.Combine(kioskDirectory, "index.html");
            if (!string.Equals(Path.GetFullPath(sourceHtmlPath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourceHtmlPath, destPath, true);
            }
        }

        /// <summary>
        /// Simple static analysis of a single custom HTML file:
        /// extracts deduplicated HTTP/HTTPS a href URLs and emits simple warnings for external/relative resources.
        /// Does NOT execute JS, parse dynamic scripts, follow redirects, or rewrite HTML.
        /// </summary>
        public static HtmlImportAnalysis AnalyzeCustomHtmlFile(string htmlFilePath)
        {
            if (string.IsNullOrWhiteSpace(htmlFilePath) || !File.Exists(htmlFilePath))
            {
                throw new FileNotFoundException("找不到 HTML 檔案。", htmlFilePath);
            }
            string html = File.ReadAllText(htmlFilePath, Encoding.UTF8);
            return AnalyzeCustomHtmlContent(html, htmlFilePath);
        }

        public static HtmlImportAnalysis AnalyzeCustomHtmlContent(string html, string sourcePath)
        {
            HtmlImportAnalysis analysis = new HtmlImportAnalysis();
            analysis.SourcePath = sourcePath;
            if (string.IsNullOrEmpty(html))
            {
                return analysis;
            }

            // 1. Extract static <a ... href="..."> HTTP/HTTPS links (deduplicated).
            Regex anchorHrefRegex = new Regex(
                @"<a\b[^>]*?\bhref\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);

            HashSet<string> seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match m in anchorHrefRegex.Matches(html))
            {
                string raw = m.Groups[1].Success ? m.Groups[1].Value :
                             m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                string decoded = WebUtility.HtmlDecode((raw ?? string.Empty).Trim());
                if (IsSafeHttpUrl(decoded) && seenUrls.Add(decoded))
                {
                    analysis.DiscoveredUrls.Add(decoded);
                    string derived = DeriveHostFilter(decoded);
                    if (!string.IsNullOrEmpty(derived) && seenRules.Add(derived))
                    {
                        analysis.DerivedAllowRules.Add(derived);
                    }
                }
            }

            // 2. Simple static warnings for external script/link/img/iframe/CSS url() and relative paths.
            Regex scriptSrcRegex = new Regex(@"<script\b[^>]*?\bsrc\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            CollectResourceWarnings(scriptSrcRegex, html, "外部或相對 <script src>", analysis.ResourceWarnings);

            Regex linkHrefRegex = new Regex(@"<link\b[^>]*?\bhref\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            CollectResourceWarnings(linkHrefRegex, html, "外部或相對 <link href>", analysis.ResourceWarnings);

            Regex imgSrcRegex = new Regex(@"<img\b[^>]*?\bsrc\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            CollectResourceWarnings(imgSrcRegex, html, "外部或相對 <img src>", analysis.ResourceWarnings);

            Regex iframeSrcRegex = new Regex(@"<iframe\b[^>]*?\bsrc\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            CollectResourceWarnings(iframeSrcRegex, html, "外部或相對 <iframe src>", analysis.ResourceWarnings);

            Regex cssImportRegex = new Regex(@"@import\s+(?:url\(\s*['""]?([^'""\)]+)['""]?\s*\)|['""]([^'""]+)['""])", RegexOptions.IgnoreCase);
            HashSet<string> seenWarn = new HashSet<string>(analysis.ResourceWarnings, StringComparer.OrdinalIgnoreCase);
            foreach (Match m in cssImportRegex.Matches(html))
            {
                string raw = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim();
                if (!string.IsNullOrEmpty(raw) && !raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    string warn = "CSS @import 引用資源：" + ShortenForDisplay(raw);
                    if (seenWarn.Add(warn) && analysis.ResourceWarnings.Count < 40)
                    {
                        analysis.ResourceWarnings.Add(warn);
                    }
                }
            }

            if (Regex.IsMatch(html, @"<script\b", RegexOptions.IgnoreCase))
            {
                string jsNote = "提醒：檔案含 <script> 標籤；本工具不分析動態 JavaScript 產生的連結或轉址，請於 Kiosk 實測補充。";
                if (seenWarn.Add(jsNote))
                {
                    analysis.ResourceWarnings.Add(jsNote);
                }
            }

            return analysis;
        }

        private static void CollectResourceWarnings(Regex regex, string html, string label, List<string> warnings)
        {
            HashSet<string> seen = new HashSet<string>(warnings, StringComparer.OrdinalIgnoreCase);
            foreach (Match m in regex.Matches(html))
            {
                string raw = m.Groups[1].Success ? m.Groups[1].Value :
                             m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                string decoded = WebUtility.HtmlDecode((raw ?? string.Empty).Trim());
                if (string.IsNullOrEmpty(decoded) ||
                    decoded.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                    decoded.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                string kind = (decoded.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                               decoded.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                               decoded.StartsWith("//", StringComparison.Ordinal))
                    ? "外部"
                    : "相對/本機";
                string msg = string.Format("{0}（{1}）：{2}", label, kind, ShortenForDisplay(decoded));
                if (seen.Add(msg) && warnings.Count < 40)
                {
                    warnings.Add(msg);
                }
            }
        }

        public static string DeriveHostFilter(string httpUrl)
        {
            if (!IsSafeHttpUrl(httpUrl))
            {
                return null;
            }
            Uri uri = new Uri(httpUrl.Trim(), UriKind.Absolute);
            string scheme = uri.Scheme.ToLowerInvariant();
            string host = uri.Host.ToLowerInvariant();
            if (uri.IsDefaultPort)
            {
                return string.Format("{0}://{1}", scheme, host);
            }
            return string.Format("{0}://{1}:{2}", scheme, host, uri.Port);
        }

        private static bool IsSafeImageDataUri(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }
            return value.Trim().StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);
        }

        private static string EscapeCssSingleQuotedUrl(string value)
        {
            return (value ?? string.Empty)
                .Trim()
                .Replace("\\", "\\\\")
                .Replace("'", "\\'")
                .Replace("\r", string.Empty)
                .Replace("\n", string.Empty);
        }

        private static string ShortenForDisplay(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Length > 100 ? (text.Substring(0, 97) + "...") : text;
        }

        private static string NormalizeColorKey(string key)
        {
            string k = (key ?? string.Empty).ToLowerInvariant();
            for (int i = 0; i < BuiltInColorKeys.Length; i++)
            {
                if (BuiltInColorKeys[i] == k) return k;
            }
            return "blue";
        }

        private static string GetBuiltInSvgIcon(string key)
        {
            switch ((key ?? string.Empty).ToLowerInvariant())
            {
                case "school":
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M22 10L12 5 2 10l10 5 10-5z\"/><path d=\"M6 12v5c3 3 9 3 12 0v-5\"/></svg>";
                case "globe":
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><circle cx=\"12\" cy=\"12\" r=\"10\"/><line x1=\"2\" y1=\"12\" x2=\"22\" y2=\"12\"/><path d=\"M12 2a15.3 15.3 0 0 1 4 10 15.3 15.3 0 0 1-4 10 15.3 15.3 0 0 1-4-10 15.3 15.3 0 0 1 4-10z\"/></svg>";
                case "laptop":
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"3\" y=\"4\" width=\"18\" height=\"12\" rx=\"2\"/><line x1=\"2\" y1=\"20\" x2=\"22\" y2=\"20\"/></svg>";
                case "star":
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><polygon points=\"12 2 15.09 8.26 22 9.27 17 14.14 18.18 21.02 12 17.77 5.82 21.02 7 14.14 2 9.27 8.91 8.26 12 2\"/></svg>";
                case "compass":
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><circle cx=\"12\" cy=\"12\" r=\"10\"/><polygon points=\"16.24 7.76 14.12 14.12 7.76 16.24 9.88 9.88 16.24 7.76\"/></svg>";
                case "news":
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 22h16a2 2 0 0 0 2-2V4a2 2 0 0 0-2-2H8a2 2 0 0 0-2 2v16a2 2 0 0 1-2 2zm0 0a2 2 0 0 1-2-2v-9c0-1.1.9-2 2-2h2\"/><line x1=\"10\" y1=\"6\" x2=\"18\" y2=\"6\"/><line x1=\"10\" y1=\"10\" x2=\"18\" y2=\"10\"/><line x1=\"10\" y1=\"14\" x2=\"14\" y2=\"14\"/></svg>";
                case "video":
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><polygon points=\"23 7 16 12 23 17 23 7\"/><rect x=\"1\" y=\"5\" width=\"15\" height=\"14\" rx=\"2\"/></svg>";
                default:
                    return "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 19.5A2.5 2.5 0 0 1 6.5 17H20\"/><path d=\"M6.5 2H20v20H6.5A2.5 2.5 0 0 1 4 19.5v-15A2.5 2.5 0 0 1 6.5 2z\"/></svg>";
            }
        }
    }
}

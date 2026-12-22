using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace KioskSetup
{
    public enum WebsiteImportSourceKind
    {
        None,
        Folder,
        ZipFile
    }

    public sealed class WebsiteImportValidation
    {
        public WebsiteImportSourceKind SourceKind { get; set; }
        public string SourcePath { get; set; }
        public string ZipRootPrefix { get; set; }
        public int FileCount { get; set; }
        public int DirectoryCount { get; set; }
    }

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
            return
                "請生成適合 Microsoft Edge Kiosk Public Browsing 的本地首頁，可選擇以下任一種形式：\r\n" +
                "1. 自包含單頁 HTML（index.html）：CSS/JS/SVG/Base64 圖片全部內嵌，無外部相依。\r\n" +
                "2. 完整本地網站（資料夾或 ZIP，入口為根 index.html）：各子頁、圖片、PDF、影片及其他本地素材使用相對路徑。\r\n" +
                "兩種形式皆請另行獨立交付一份 whitelist.txt（放在 HTML／網站資料夾或 ZIP 之外並列，勿包入 ZIP 或網站資料夾內），每行一筆所需的明確 http:// 或 https:// 規則（涵蓋子頁、動態連結、轉址與外部資源，勿使用 * 或任意廣泛萬用規則）。\r\n" +
                "提醒：KioskSetup 匯入時僅掃描入口 index.html 的可辨識靜態外部連結，不會自動掃描其他子頁；請由教師於「白名單管理」手動匯入 whitelist.txt、確認並套用，並於 Kiosk 實機測試。";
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
            if (string.IsNullOrWhiteSpace(kioskDirectory))
            {
                throw new ArgumentException("目標 Kiosk 目錄不可為空。", "kioskDirectory");
            }
            string html = GenerateTemplateHtml(settings);
            string fullDir = NormalizeDirNoTrailingSep(kioskDirectory);
            EnsurePathIsNotReparsePoint(fullDir, "Kiosk 根目錄");
            Directory.CreateDirectory(fullDir);
            string websiteDir = KioskAccess.GetWebsiteDirectory(fullDir);
            if (File.Exists(websiteDir))
            {
                throw new IOException("目標網站路徑 website 為檔案而非資料夾，無法寫入首頁：" + websiteDir);
            }
            EnsurePathIsNotReparsePoint(websiteDir, "網站目錄 website");
            Directory.CreateDirectory(websiteDir);
            string indexPath = Path.Combine(websiteDir, "index.html");
            EnsurePathIsNotReparsePoint(indexPath, "首頁檔案 website\\index.html");
            File.WriteAllText(indexPath, html, new UTF8Encoding(false));
        }

        public static void DeployTemplateHomepage(string kioskDirectory, KioskSettings settings)
        {
            string html = GenerateTemplateHtml(settings);
            ReplaceWebsiteWithStaging(kioskDirectory, delegate(string stagingDir, string stagingPrefix)
            {
                string destIndex = Path.GetFullPath(Path.Combine(stagingDir, "index.html"));
                EnsureWithinStaging(destIndex, stagingPrefix);
                File.WriteAllText(destIndex, html, new UTF8Encoding(false));
            });
        }

        public static void DeployCustomHtmlHomepage(string sourceHtmlPath, string kioskDirectory)
        {
            if (string.IsNullOrWhiteSpace(sourceHtmlPath) || !File.Exists(sourceHtmlPath))
            {
                throw new FileNotFoundException("找不到要匯入的 HTML 檔案。", sourceHtmlPath);
            }
            string fullSource = Path.GetFullPath(sourceHtmlPath);
            EnsurePathIsNotReparsePoint(fullSource, "來源 HTML 檔案");

            ReplaceWebsiteWithStaging(kioskDirectory, delegate(string stagingDir, string stagingPrefix)
            {
                string destIndex = Path.GetFullPath(Path.Combine(stagingDir, "index.html"));
                EnsureWithinStaging(destIndex, stagingPrefix);
                using (FileStream input = new FileStream(fullSource, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream output = new FileStream(destIndex, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
            });
        }

        public static void EnsurePathIsNotReparsePoint(string path, string description)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }
            if ((Directory.Exists(path) || File.Exists(path)) && IsReparsePoint(path))
            {
                throw new IOException(string.Format(
                    "偵測到{0}為符號連結或目錄連接點，基於安全考量已拒絕操作：{1}",
                    string.IsNullOrEmpty(description) ? "目標路徑" : description,
                    path));
            }
        }

        public static bool HasValidWebsiteEntry(string kioskDirectory)
        {
            if (string.IsNullOrWhiteSpace(kioskDirectory))
            {
                return false;
            }
            string fullDir = Path.GetFullPath(kioskDirectory);
            if (!Directory.Exists(fullDir) || IsReparsePoint(fullDir))
            {
                return false;
            }
            string websiteDir = KioskAccess.GetWebsiteDirectory(fullDir);
            if (!Directory.Exists(websiteDir) || IsReparsePoint(websiteDir))
            {
                return false;
            }
            string indexPath = Path.Combine(websiteDir, "index.html");
            return File.Exists(indexPath) && !IsReparsePoint(indexPath);
        }

        /// <summary>
        /// Inspects whether the Kiosk root directory is blank (non-existent or verified empty)
        /// or contains any files/subdirectories. Unreadable directories or reparse points are never treated as empty.
        /// </summary>
        public static void InspectKioskDirectoryContent(
            string kioskDirectory,
            out bool isEmpty,
            out bool hasAnyContent,
            out string error)
        {
            isEmpty = false;
            hasAnyContent = true;
            error = null;

            if (string.IsNullOrWhiteSpace(kioskDirectory))
            {
                error = "未指定 Kiosk 目錄。";
                return;
            }

            try
            {
                string fullDir = NormalizeDirNoTrailingSep(kioskDirectory);
                if (File.Exists(fullDir))
                {
                    error = "Kiosk 根路徑為檔案而非資料夾：" + fullDir;
                    return;
                }
                if (!Directory.Exists(fullDir))
                {
                    isEmpty = true;
                    hasAnyContent = false;
                    return;
                }
                if (IsReparsePoint(fullDir))
                {
                    error = "偵測到 Kiosk 根目錄為符號連結或目錄連接點：" + fullDir;
                    return;
                }

                string[] entries = Directory.GetFileSystemEntries(fullDir);
                if (entries.Length == 0)
                {
                    isEmpty = true;
                    hasAnyContent = false;
                }
                else
                {
                    isEmpty = false;
                    hasAnyContent = true;
                }
            }
            catch (Exception ex)
            {
                isEmpty = false;
                hasAnyContent = true;
                error = ex.Message;
            }
        }

        public static bool IsReparsePoint(string path)
        {
            FileAttributes attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }

        public static WebsiteImportValidation ValidateWebsiteFolderSource(string sourceFolderPath, string kioskDirectory)
        {
            if (string.IsNullOrWhiteSpace(sourceFolderPath))
            {
                throw new ArgumentException("請選擇要匯入的網站資料夾。", "sourceFolderPath");
            }
            string fullSource = NormalizeDirNoTrailingSep(sourceFolderPath);
            if (!Directory.Exists(fullSource))
            {
                throw new DirectoryNotFoundException("找不到選取的網站資料夾：" + fullSource);
            }
            if (IsReparsePoint(fullSource))
            {
                throw new InvalidOperationException("來源資料夾為目錄連接點或符號連結，基於安全考量已拒絕匯入：" + fullSource);
            }

            if (!string.IsNullOrWhiteSpace(kioskDirectory))
            {
                string fullKiosk = NormalizeDirNoTrailingSep(kioskDirectory);
                string fullWebsite = NormalizeDirNoTrailingSep(KioskAccess.GetWebsiteDirectory(kioskDirectory));
                if (IsSameOrSubPath(fullSource, fullWebsite) ||
                    IsSameOrSubPath(fullWebsite, fullSource) ||
                    string.Equals(fullSource, fullKiosk, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "來源資料夾與目標網站目錄相同或互相包含。若要直接編輯已匯入網站，請開啟網站資料夾管理，無須重新匯入。");
                }
            }

            string rootIndex = Path.Combine(fullSource, "index.html");
            if (!File.Exists(rootIndex))
            {
                throw new FileNotFoundException(
                    "選取的資料夾根目錄找不到 index.html。請選擇直接包含 index.html 的網站根目錄。",
                    rootIndex);
            }
            if (IsReparsePoint(rootIndex))
            {
                throw new InvalidOperationException("來源 index.html 為符號連結，已拒絕匯入。");
            }

            int fileCount = 0;
            int dirCount = 0;
            HashSet<string> seenRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ValidateFolderTreeRecursive(fullSource, fullSource, seenRelPaths, ref fileCount, ref dirCount);

            WebsiteImportValidation result = new WebsiteImportValidation();
            result.SourceKind = WebsiteImportSourceKind.Folder;
            result.SourcePath = fullSource;
            result.ZipRootPrefix = string.Empty;
            result.FileCount = fileCount;
            result.DirectoryCount = dirCount;
            return result;
        }

        public static WebsiteImportValidation ValidateWebsiteZipSource(string zipFilePath)
        {
            return ValidateWebsiteZipSource(zipFilePath, null);
        }

        public static WebsiteImportValidation ValidateWebsiteZipSource(string zipFilePath, string kioskDirectory)
        {
            if (string.IsNullOrWhiteSpace(zipFilePath))
            {
                throw new ArgumentException("請選擇要匯入的 ZIP 壓縮檔。", "zipFilePath");
            }
            string fullZip = Path.GetFullPath(zipFilePath);
            if (!File.Exists(fullZip))
            {
                throw new FileNotFoundException("找不到選取的 ZIP 壓縮檔。", fullZip);
            }
            if (IsReparsePoint(fullZip))
            {
                throw new InvalidOperationException("選取的 ZIP 壓縮檔為符號連結，基於安全考量已拒絕匯入。");
            }

            if (!string.IsNullOrWhiteSpace(kioskDirectory))
            {
                string fullWebsite = NormalizeDirNoTrailingSep(KioskAccess.GetWebsiteDirectory(kioskDirectory));
                string zipDir = Path.GetDirectoryName(fullZip);
                if (!string.IsNullOrEmpty(zipDir) && IsSameOrSubPath(zipDir, fullWebsite))
                {
                    throw new InvalidOperationException(
                        "來源 ZIP 壓縮檔位於即將置換的 website 目錄內，請先將 ZIP 移至其他資料夾後再匯入。");
                }
            }

            List<ParsedZipEntry> parsedEntries = new List<ParsedZipEntry>();
            using (ZipArchive archive = ZipFile.OpenRead(fullZip))
            {
                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = archive.Entries[i];
                    EnsureZipEntryNotLink(entry);
                    ParsedZipEntry parsed = ParseAndValidateZipEntryName(entry.FullName);
                    parsedEntries.Add(parsed);
                }
            }

            bool hasAnyFile = false;
            bool hasRootIndex = false;
            HashSet<string> topSegments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string firstTopSegment = null;

            for (int i = 0; i < parsedEntries.Count; i++)
            {
                ParsedZipEntry pe = parsedEntries[i];
                if (pe.Segments.Length == 0)
                {
                    continue;
                }
                if (topSegments.Add(pe.Segments[0]) && firstTopSegment == null)
                {
                    firstTopSegment = pe.Segments[0];
                }
                if (!pe.IsDirectory)
                {
                    hasAnyFile = true;
                    if (pe.Segments.Length == 1 &&
                        string.Equals(pe.Segments[0], "index.html", StringComparison.OrdinalIgnoreCase))
                    {
                        hasRootIndex = true;
                    }
                }
            }

            if (!hasAnyFile)
            {
                throw new InvalidOperationException("ZIP 壓縮檔中沒有任何檔案。");
            }

            int stripCount = 0;
            string zipRootPrefix = string.Empty;
            if (hasRootIndex)
            {
                stripCount = 0;
                zipRootPrefix = string.Empty;
            }
            else if (topSegments.Count == 1 && !string.IsNullOrEmpty(firstTopSegment))
            {
                bool hasSingleWrapperIndex = false;
                for (int i = 0; i < parsedEntries.Count; i++)
                {
                    ParsedZipEntry pe = parsedEntries[i];
                    if (!pe.IsDirectory && pe.Segments.Length == 1)
                    {
                        throw new InvalidOperationException(
                            "ZIP 壓縮檔頂層包含與外包資料夾同名的檔案，存在路徑衝突，已拒絕匯入：" + pe.Segments[0]);
                    }
                    if (!pe.IsDirectory &&
                        pe.Segments.Length == 2 &&
                        string.Equals(pe.Segments[1], "index.html", StringComparison.OrdinalIgnoreCase))
                    {
                        hasSingleWrapperIndex = true;
                    }
                }
                if (!hasSingleWrapperIndex)
                {
                    throw new InvalidOperationException(
                        "ZIP 壓縮檔的唯一外包資料夾內找不到 index.html。請確認網站根目錄直接包含 index.html 後重新壓縮。");
                }
                stripCount = 1;
                zipRootPrefix = firstTopSegment + "/";
            }
            else
            {
                throw new InvalidOperationException(
                    "ZIP 壓縮檔根目錄找不到 index.html（僅接受入口直接位於壓縮根目錄，或僅有一層外包資料夾且其內直接包含 index.html 的格式）。請重新壓縮後再匯入。");
            }

            HashSet<string> fileRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> dirRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < parsedEntries.Count; i++)
            {
                ParsedZipEntry pe = parsedEntries[i];
                if (pe.Segments.Length <= stripCount)
                {
                    continue;
                }

                int remaining = pe.Segments.Length - stripCount;
                string[] relSegs = new string[remaining];
                Array.Copy(pe.Segments, stripCount, relSegs, 0, remaining);
                string relPath = string.Join("/", relSegs);

                if (pe.IsDirectory)
                {
                    dirRelPaths.Add(relPath);
                    AddParentDirectoryPaths(relSegs, relSegs.Length - 1, dirRelPaths);
                }
                else
                {
                    if (!fileRelPaths.Add(relPath))
                    {
                        throw new InvalidOperationException("ZIP 壓縮檔包含大小寫重複或覆寫衝突的檔案路徑：" + relPath);
                    }
                    AddParentDirectoryPaths(relSegs, relSegs.Length - 1, dirRelPaths);
                }
            }

            foreach (string fileRel in fileRelPaths)
            {
                if (dirRelPaths.Contains(fileRel))
                {
                    throw new InvalidOperationException("ZIP 壓縮檔包含同名的檔案與資料夾衝突：" + fileRel);
                }
            }

            WebsiteImportValidation result = new WebsiteImportValidation();
            result.SourceKind = WebsiteImportSourceKind.ZipFile;
            result.SourcePath = fullZip;
            result.ZipRootPrefix = zipRootPrefix;
            result.FileCount = fileRelPaths.Count;
            result.DirectoryCount = dirRelPaths.Count;
            return result;
        }

        public static void DeployWebsiteFromSource(WebsiteImportValidation validation, string kioskDirectory)
        {
            if (validation == null || validation.SourceKind == WebsiteImportSourceKind.None)
            {
                throw new ArgumentException("未提供有效的本地網站來源。", "validation");
            }
            if (string.IsNullOrWhiteSpace(kioskDirectory))
            {
                throw new ArgumentException("目標 Kiosk 目錄不可為空。", "kioskDirectory");
            }

            string fullKiosk = NormalizeDirNoTrailingSep(kioskDirectory);

            // Re-validate source before touching existing website directory.
            WebsiteImportValidation verified = validation.SourceKind == WebsiteImportSourceKind.Folder
                ? ValidateWebsiteFolderSource(validation.SourcePath, fullKiosk)
                : ValidateWebsiteZipSource(validation.SourcePath, fullKiosk);

            ReplaceWebsiteWithStaging(fullKiosk, delegate(string stagingDir, string stagingPrefix)
            {
                if (verified.SourceKind == WebsiteImportSourceKind.Folder)
                {
                    CopyFolderTreeToStaging(verified.SourcePath, stagingDir, stagingPrefix);
                }
                else
                {
                    ExtractZipToStaging(verified, stagingDir, stagingPrefix);
                }
            });
        }

        private static void ReplaceWebsiteWithStaging(string kioskDirectory, Action<string, string> populateStaging)
        {
            if (string.IsNullOrWhiteSpace(kioskDirectory))
            {
                throw new ArgumentException("目標 Kiosk 目錄不可為空。", "kioskDirectory");
            }

            string fullKiosk = NormalizeDirNoTrailingSep(kioskDirectory);
            if (File.Exists(fullKiosk))
            {
                throw new IOException("目標 Kiosk 根路徑為檔案而非資料夾：" + fullKiosk);
            }
            if (!Directory.Exists(fullKiosk))
            {
                Directory.CreateDirectory(fullKiosk);
            }
            EnsurePathIsNotReparsePoint(fullKiosk, "目標 Kiosk 目錄");

            string websiteDir = KioskAccess.GetWebsiteDirectory(fullKiosk);
            if (File.Exists(websiteDir))
            {
                throw new IOException("目標網站路徑 website 為檔案而非資料夾，無法置換：" + websiteDir);
            }
            if (Directory.Exists(websiteDir))
            {
                EnsureNoReparsePointsInTree(websiteDir);
            }

            string stagingDir = Path.Combine(fullKiosk, ".website_staging_" + Guid.NewGuid().ToString("N").Substring(0, 12));
            string stagingPrefix = stagingDir + Path.DirectorySeparatorChar;

            try
            {
                Directory.CreateDirectory(stagingDir);
                populateStaging(stagingDir, stagingPrefix);

                string stagedIndex = Path.Combine(stagingDir, "index.html");
                if (!File.Exists(stagedIndex) || IsReparsePoint(stagedIndex))
                {
                    throw new FileNotFoundException("網站暫存準備完成後找不到有效入口 index.html。", stagedIndex);
                }

                if (Directory.Exists(websiteDir))
                {
                    SafeDeleteDirectoryTree(websiteDir);
                }

                Directory.Move(stagingDir, websiteDir);
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    try
                    {
                        SafeDeleteDirectoryTree(stagingDir);
                    }
                    catch
                    {
                        // Best-effort cleanup of one-shot staging directory.
                    }
                }
            }
        }

        public static void SafeClearDirectoryContents(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new ArgumentException("目標目錄不可為空。", "directoryPath");
            }

            string fullDir = NormalizeDirNoTrailingSep(directoryPath);
            string driveRoot = NormalizeDirNoTrailingSep(Path.GetPathRoot(fullDir));
            if (string.Equals(fullDir, driveRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("基於安全考量，拒絕清空磁碟根目錄：" + fullDir);
            }
            if (File.Exists(fullDir))
            {
                throw new IOException("目標路徑為檔案而非資料夾：" + fullDir);
            }
            if (!Directory.Exists(fullDir))
            {
                throw new DirectoryNotFoundException("找不到目標 Kiosk 根目錄，無法確認存在並保留根目錄：" + fullDir);
            }

            EnsurePathIsNotReparsePoint(fullDir, "Kiosk 根目錄");
            EnsureNoReparsePointsInTree(fullDir);

            string[] files = Directory.GetFiles(fullDir);
            for (int i = 0; i < files.Length; i++)
            {
                if (IsReparsePoint(files[i]))
                {
                    throw new IOException("偵測到不安全的符號連結檔案，已停止刪除：" + files[i]);
                }
                File.Delete(files[i]);
            }

            string[] subDirs = Directory.GetDirectories(fullDir);
            for (int i = 0; i < subDirs.Length; i++)
            {
                DeleteDirectoryTreeNoFollow(subDirs[i]);
            }

            if (!Directory.Exists(fullDir) || IsReparsePoint(fullDir))
            {
                throw new IOException("清空後無法確認目標根目錄存在且安全：" + fullDir);
            }
            if (Directory.GetFileSystemEntries(fullDir).Length != 0)
            {
                throw new IOException("清空作業完成後目錄仍殘留未刪除項目：" + fullDir);
            }
        }

        public static void EnsureNoReparsePointsInTree(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                return;
            }
            if (IsReparsePoint(directoryPath))
            {
                throw new IOException("偵測到不安全的目錄連接點或符號連結，已停止操作：" + directoryPath);
            }

            string[] files = Directory.GetFiles(directoryPath);
            for (int i = 0; i < files.Length; i++)
            {
                if (IsReparsePoint(files[i]))
                {
                    throw new IOException("偵測到不安全的符號連結檔案，已停止操作：" + files[i]);
                }
            }

            string[] subDirs = Directory.GetDirectories(directoryPath);
            for (int i = 0; i < subDirs.Length; i++)
            {
                EnsureNoReparsePointsInTree(subDirs[i]);
            }
        }

        public static void SafeDeleteDirectoryTree(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                return;
            }
            EnsureNoReparsePointsInTree(directoryPath);
            DeleteDirectoryTreeNoFollow(directoryPath);
        }

        private static void DeleteDirectoryTreeNoFollow(string directoryPath)
        {
            if (IsReparsePoint(directoryPath))
            {
                throw new IOException("偵測到不安全的目錄連接點或符號連結，已停止刪除：" + directoryPath);
            }

            string[] files = Directory.GetFiles(directoryPath);
            for (int i = 0; i < files.Length; i++)
            {
                if (IsReparsePoint(files[i]))
                {
                    throw new IOException("偵測到不安全的符號連結檔案，已停止刪除：" + files[i]);
                }
                File.Delete(files[i]);
            }

            string[] subDirs = Directory.GetDirectories(directoryPath);
            for (int i = 0; i < subDirs.Length; i++)
            {
                DeleteDirectoryTreeNoFollow(subDirs[i]);
            }

            Directory.Delete(directoryPath, false);
        }

        private static void ValidateFolderTreeRecursive(
            string rootSource,
            string currentDir,
            HashSet<string> seenRelPaths,
            ref int fileCount,
            ref int dirCount)
        {
            string[] subDirs = Directory.GetDirectories(currentDir);
            for (int i = 0; i < subDirs.Length; i++)
            {
                string sub = subDirs[i];
                if (IsReparsePoint(sub))
                {
                    throw new InvalidOperationException("來源網站內含目錄連接點或符號連結，已拒絕匯入：" + sub);
                }
                string name = Path.GetFileName(sub);
                ValidatePathSegment(name, sub);
                string rel = GetRelativeSubPath(rootSource, sub);
                if (!seenRelPaths.Add("D:" + rel))
                {
                    throw new InvalidOperationException("來源網站包含路徑衝突：" + rel);
                }
                dirCount++;
                ValidateFolderTreeRecursive(rootSource, sub, seenRelPaths, ref fileCount, ref dirCount);
            }

            string[] files = Directory.GetFiles(currentDir);
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                if (IsReparsePoint(file))
                {
                    throw new InvalidOperationException("來源網站內含符號連結檔案，已拒絕匯入：" + file);
                }
                string name = Path.GetFileName(file);
                ValidatePathSegment(name, file);
                string rel = GetRelativeSubPath(rootSource, file);
                if (!seenRelPaths.Add("F:" + rel))
                {
                    throw new InvalidOperationException("來源網站包含路徑衝突：" + rel);
                }
                fileCount++;
            }
        }

        private static void CopyFolderTreeToStaging(string sourceDir, string targetDir, string stagingPrefix)
        {
            if (IsReparsePoint(sourceDir))
            {
                throw new InvalidOperationException("來源資料夾為目錄連接點或符號連結，已拒絕複製：" + sourceDir);
            }

            string[] files = Directory.GetFiles(sourceDir);
            for (int i = 0; i < files.Length; i++)
            {
                string srcFile = files[i];
                if (IsReparsePoint(srcFile))
                {
                    throw new InvalidOperationException("來源檔案為符號連結，已拒絕複製：" + srcFile);
                }
                string name = Path.GetFileName(srcFile);
                ValidatePathSegment(name, srcFile);
                string destFile = Path.GetFullPath(Path.Combine(targetDir, name));
                EnsureWithinStaging(destFile, stagingPrefix);
                using (FileStream input = new FileStream(srcFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream output = new FileStream(destFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
            }

            string[] subDirs = Directory.GetDirectories(sourceDir);
            for (int i = 0; i < subDirs.Length; i++)
            {
                string srcSub = subDirs[i];
                if (IsReparsePoint(srcSub))
                {
                    throw new InvalidOperationException("來源子目錄為目錄連接點或符號連結，已拒絕複製：" + srcSub);
                }
                string name = Path.GetFileName(srcSub);
                ValidatePathSegment(name, srcSub);
                string destSub = Path.GetFullPath(Path.Combine(targetDir, name));
                EnsureWithinStaging(destSub, stagingPrefix);
                Directory.CreateDirectory(destSub);
                CopyFolderTreeToStaging(srcSub, destSub, stagingPrefix);
            }
        }

        private static void ExtractZipToStaging(WebsiteImportValidation verified, string stagingDir, string stagingPrefix)
        {
            int stripCount = string.IsNullOrEmpty(verified.ZipRootPrefix) ? 0 : 1;
            using (ZipArchive archive = ZipFile.OpenRead(verified.SourcePath))
            {
                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = archive.Entries[i];
                    EnsureZipEntryNotLink(entry);
                    ParsedZipEntry parsed = ParseAndValidateZipEntryName(entry.FullName);
                    if (parsed.Segments.Length <= stripCount)
                    {
                        continue;
                    }

                    int remaining = parsed.Segments.Length - stripCount;
                    string destPath = stagingDir;
                    for (int s = 0; s < remaining; s++)
                    {
                        destPath = Path.Combine(destPath, parsed.Segments[stripCount + s]);
                    }
                    string fullDest = Path.GetFullPath(destPath);
                    EnsureWithinStaging(fullDest, stagingPrefix);

                    if (parsed.IsDirectory)
                    {
                        Directory.CreateDirectory(fullDest);
                    }
                    else
                    {
                        string parentDir = Path.GetDirectoryName(fullDest);
                        if (!string.IsNullOrEmpty(parentDir))
                        {
                            Directory.CreateDirectory(parentDir);
                        }
                        using (Stream input = entry.Open())
                        using (FileStream output = new FileStream(fullDest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            input.CopyTo(output);
                        }
                    }
                }
            }
        }

        private static void EnsureZipEntryNotLink(ZipArchiveEntry entry)
        {
            if (entry == null)
            {
                return;
            }
            int extAttr = entry.ExternalAttributes;
            int unixFileType = (extAttr >> 16) & 0xF000;
            if (unixFileType == 0xA000)
            {
                throw new InvalidOperationException(
                    "ZIP 壓縮檔包含可辨識的符號連結項目（Unix symlink），基於安全考量已拒絕匯入：" + entry.FullName);
            }
            int winAttrs = extAttr & 0xFFFF;
            if ((winAttrs & (int)FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException(
                    "ZIP 壓縮檔包含可辨識的 Windows 連結點／符號連結項目，基於安全考量已拒絕匯入：" + entry.FullName);
            }
        }

        private static void EnsureWithinStaging(string fullDestPath, string stagingPrefix)
        {
            if (!fullDestPath.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("偵測到越界寫入路徑，已中止匯入：" + fullDestPath);
            }
        }

        private sealed class ParsedZipEntry
        {
            public string[] Segments;
            public bool IsDirectory;
        }

        private static ParsedZipEntry ParseAndValidateZipEntryName(string rawFullName)
        {
            if (string.IsNullOrEmpty(rawFullName))
            {
                throw new InvalidOperationException("ZIP 壓縮檔包含空白項目路徑。");
            }
            if (rawFullName.IndexOf('\0') >= 0 || rawFullName.IndexOf(':') >= 0)
            {
                throw new InvalidOperationException("ZIP 壓縮檔包含不合法或含磁碟代號的路徑：" + rawFullName);
            }
            if (rawFullName.StartsWith("/", StringComparison.Ordinal) ||
                rawFullName.StartsWith("\\", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("ZIP 壓縮檔包含絕對路徑或 UNC 路徑，已拒絕匯入：" + rawFullName);
            }

            string normalized = rawFullName.Replace('\\', '/');
            bool isDir = normalized.EndsWith("/", StringComparison.Ordinal);
            string trimmed = isDir ? normalized.TrimEnd('/') : normalized;
            if (trimmed.Length == 0)
            {
                ParsedZipEntry emptyDir = new ParsedZipEntry();
                emptyDir.Segments = new string[0];
                emptyDir.IsDirectory = true;
                return emptyDir;
            }

            string[] segs = trimmed.Split('/');
            for (int i = 0; i < segs.Length; i++)
            {
                ValidatePathSegment(segs[i], rawFullName);
            }

            ParsedZipEntry parsed = new ParsedZipEntry();
            parsed.Segments = segs;
            parsed.IsDirectory = isDir;
            return parsed;
        }

        private static readonly HashSet<string> ReservedWindowsNames = new HashSet<string>(
            new string[]
            {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
            },
            StringComparer.OrdinalIgnoreCase);

        private static void ValidatePathSegment(string segment, string originalPath)
        {
            if (string.IsNullOrEmpty(segment) || segment == "." || segment == "..")
            {
                throw new InvalidOperationException("偵測到不安全或含路徑穿越（..）的項目：" + originalPath);
            }
            if (segment.EndsWith(" ", StringComparison.Ordinal) || segment.EndsWith(".", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("偵測到尾端含空白或句點的非法名稱：" + originalPath);
            }
            char[] invalidChars = Path.GetInvalidFileNameChars();
            if (segment.IndexOfAny(invalidChars) >= 0)
            {
                throw new InvalidOperationException("偵測到含非法字元的檔名或目錄名：" + originalPath);
            }
            int dotIdx = segment.IndexOf('.');
            string baseName = dotIdx >= 0 ? segment.Substring(0, dotIdx) : segment;
            if (ReservedWindowsNames.Contains(baseName))
            {
                throw new InvalidOperationException("偵測到 Windows 保留裝置名稱，已拒絕匯入：" + originalPath);
            }
        }

        private static void AddParentDirectoryPaths(string[] segments, int parentCount, HashSet<string> dirSet)
        {
            if (parentCount <= 0)
            {
                return;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parentCount; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(segments[i]);
                dirSet.Add(sb.ToString());
            }
        }

        private static string NormalizeDirNoTrailingSep(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.Length > 3 && (full.EndsWith("\\", StringComparison.Ordinal) || full.EndsWith("/", StringComparison.Ordinal)))
            {
                full = full.TrimEnd('\\', '/');
            }
            return full;
        }

        private static bool IsSameOrSubPath(string candidate, string baseDir)
        {
            string c = NormalizeDirNoTrailingSep(candidate);
            string b = NormalizeDirNoTrailingSep(baseDir);
            if (string.Equals(c, b, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string bPrefix = b.EndsWith("\\", StringComparison.Ordinal) ? b : (b + "\\");
            return c.StartsWith(bPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetRelativeSubPath(string rootDir, string childPath)
        {
            string r = NormalizeDirNoTrailingSep(rootDir);
            string rPrefix = r.EndsWith("\\", StringComparison.Ordinal) ? r : (r + "\\");
            string fullChild = Path.GetFullPath(childPath);
            if (fullChild.StartsWith(rPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return fullChild.Substring(rPrefix.Length).Replace('\\', '/');
            }
            return fullChild.Replace('\\', '/');
        }

        /// <summary>
        /// Analyzes ONLY the verified entry index.html of a local website folder or ZIP archive.
        /// Uses the exact ZipRootPrefix obtained from ValidateWebsiteZipSource (never EndsWith or first match).
        /// Does NOT recursively scan subpages or execute JavaScript.
        /// </summary>
        public static HtmlImportAnalysis AnalyzeWebsiteEntry(WebsiteImportValidation validation)
        {
            if (validation == null || validation.SourceKind == WebsiteImportSourceKind.None)
            {
                throw new ArgumentException("未提供有效的本地網站來源。", "validation");
            }

            if (validation.SourceKind == WebsiteImportSourceKind.Folder)
            {
                string fullFolder = NormalizeDirNoTrailingSep(validation.SourcePath);
                if (!Directory.Exists(fullFolder) || IsReparsePoint(fullFolder))
                {
                    throw new DirectoryNotFoundException("找不到或無法安全存取網站資料夾：" + fullFolder);
                }
                string entryPath = Path.Combine(fullFolder, "index.html");
                if (!File.Exists(entryPath))
                {
                    throw new FileNotFoundException("網站資料夾根目錄找不到入口 index.html。", entryPath);
                }
                EnsurePathIsNotReparsePoint(entryPath, "網站入口 index.html");
                return AnalyzeCustomHtmlFile(entryPath);
            }

            string fullZip = Path.GetFullPath(validation.SourcePath);
            if (!File.Exists(fullZip))
            {
                throw new FileNotFoundException("找不到選取的 ZIP 壓縮檔。", fullZip);
            }
            EnsurePathIsNotReparsePoint(fullZip, "網站 ZIP 壓縮檔");

            string expectedEntryPath = (validation.ZipRootPrefix ?? string.Empty) + "index.html";
            using (ZipArchive archive = ZipFile.OpenRead(fullZip))
            {
                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = archive.Entries[i];
                    EnsureZipEntryNotLink(entry);
                    string normalized = (entry.FullName ?? string.Empty).Replace('\\', '/');
                    if (normalized.EndsWith("/", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (string.Equals(normalized, expectedEntryPath, StringComparison.OrdinalIgnoreCase))
                    {
                        ParseAndValidateZipEntryName(entry.FullName);
                        using (Stream stream = entry.Open())
                        using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            string html = reader.ReadToEnd();
                            return AnalyzeCustomHtmlContent(html, fullZip + " -> " + expectedEntryPath);
                        }
                    }
                }
            }

            throw new FileNotFoundException("無法於 ZIP 驗證入口位置讀取 index.html：" + expectedEntryPath, fullZip);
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

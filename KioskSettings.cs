using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace KioskSetup
{
    public sealed class LauncherEntry
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public string IconKey { get; set; }
        public string IconImageDataUri { get; set; }
        public string ColorKey { get; set; }

        public LauncherEntry()
        {
            Name = string.Empty;
            Url = string.Empty;
            IconKey = "book";
            IconImageDataUri = string.Empty;
            ColorKey = "blue";
        }
    }

    /// <summary>
    /// Editable teacher configuration persisted in settings.json.
    /// Does NOT store administrator passwords, Kiosk SIDs, or authoritative OS Kiosk state.
    /// </summary>
    public sealed class KioskSettings
    {
        public const string ModeTemplate = "Template";
        public const string ModeCustomHtml = "CustomHtml";
        public const string DefaultManualAllowEntry = "https://edu.tw";

        public int SchemaVersion { get; set; }
        public string HomepageMode { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string FooterText { get; set; }
        public string BackgroundImageDataUri { get; set; }
        public string LogoImageDataUri { get; set; }
        public List<LauncherEntry> Entries { get; set; }
        public List<string> CustomHtmlConfirmedRules { get; set; }
        public List<string> ManualAllowlist { get; set; }
        public string DisplayName { get; set; }
        public int IdleTimeoutMinutes { get; set; }
        public int EdgeScalePercent { get; set; }
        public bool CreateDesktopShortcut { get; set; }

        public KioskSettings()
        {
            SchemaVersion = 1;
            HomepageMode = ModeTemplate;
            Title = "圖書館學習資源";
            Subtitle = "請點選下方學習網站開始查詢";
            FooterText = "使用完畢請關閉視窗";
            BackgroundImageDataUri = string.Empty;
            LogoImageDataUri = string.Empty;
            Entries = new List<LauncherEntry>();
            CustomHtmlConfirmedRules = new List<string>();
            ManualAllowlist = new List<string>();
            DisplayName = KioskAccess.DefaultDisplayName;
            IdleTimeoutMinutes = KioskAccess.DefaultIdleTimeoutMinutes;
            EdgeScalePercent = KioskAccess.DefaultEdgeScalePercent;
            CreateDesktopShortcut = false;
        }

        public static KioskSettings CreateDefault()
        {
            KioskSettings s = new KioskSettings();
            s.ManualAllowlist.Add(DefaultManualAllowEntry);
            s.Entries.Add(new LauncherEntry
            {
                Name = "教育部",
                Url = "https://www.edu.tw/",
                IconKey = "school",
                ColorKey = "blue"
            });
            return s;
        }

        public static string GetSettingsPath(string kioskDirectory)
        {
            return Path.Combine(Path.GetFullPath(kioskDirectory), "settings.json");
        }

        public static KioskSettings Load(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return CreateDefault();
            }

            string json = File.ReadAllText(filePath, Encoding.UTF8);
            JavaScriptSerializer serializer = CreateSerializer();
            KioskSettings loaded = serializer.Deserialize<KioskSettings>(json);
            if (loaded == null)
            {
                return CreateDefault();
            }
            loaded.Normalize();
            return loaded;
        }

        public static void Save(string filePath, KioskSettings settings)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Settings file path is required.", "filePath");
            }
            if (settings == null)
            {
                throw new ArgumentNullException("settings");
            }

            settings.Normalize();
            string dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            JavaScriptSerializer serializer = CreateSerializer();
            string json = serializer.Serialize(settings);
            File.WriteAllText(filePath, FormatJson(json), new UTF8Encoding(false));
        }

        public void Normalize()
        {
            SchemaVersion = 1;
            if (!string.Equals(HomepageMode, ModeCustomHtml, StringComparison.OrdinalIgnoreCase))
            {
                HomepageMode = ModeTemplate;
            }
            else
            {
                HomepageMode = ModeCustomHtml;
            }

            if (Title == null) Title = string.Empty;
            if (Subtitle == null) Subtitle = string.Empty;
            if (FooterText == null) FooterText = string.Empty;
            if (BackgroundImageDataUri == null) BackgroundImageDataUri = string.Empty;
            if (LogoImageDataUri == null) LogoImageDataUri = string.Empty;

            if (Entries == null) Entries = new List<LauncherEntry>();
            for (int i = 0; i < Entries.Count; i++)
            {
                if (Entries[i] == null)
                {
                    Entries[i] = new LauncherEntry();
                }
                if (Entries[i].Name == null) Entries[i].Name = string.Empty;
                if (Entries[i].Url == null) Entries[i].Url = string.Empty;
                if (string.IsNullOrWhiteSpace(Entries[i].IconKey)) Entries[i].IconKey = "book";
                if (Entries[i].IconImageDataUri == null) Entries[i].IconImageDataUri = string.Empty;
                if (string.IsNullOrWhiteSpace(Entries[i].ColorKey)) Entries[i].ColorKey = "blue";
            }

            if (CustomHtmlConfirmedRules == null) CustomHtmlConfirmedRules = new List<string>();
            if (ManualAllowlist == null) ManualAllowlist = new List<string>();

            if (string.IsNullOrWhiteSpace(DisplayName))
            {
                DisplayName = KioskAccess.DefaultDisplayName;
            }
            if (IdleTimeoutMinutes < 0 || IdleTimeoutMinutes > 1440)
            {
                IdleTimeoutMinutes = KioskAccess.DefaultIdleTimeoutMinutes;
            }
            if (!KioskAccess.IsSupportedScalePercent(EdgeScalePercent))
            {
                EdgeScalePercent = KioskAccess.DefaultEdgeScalePercent;
            }
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return s;
        }

        private static string FormatJson(string rawJson)
        {
            if (string.IsNullOrEmpty(rawJson))
            {
                return "{}";
            }

            StringBuilder sb = new StringBuilder(rawJson.Length + 256);
            int indent = 0;
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < rawJson.Length; i++)
            {
                char ch = rawJson[i];
                if (inString)
                {
                    sb.Append(ch);
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                switch (ch)
                {
                    case '"':
                        inString = true;
                        sb.Append(ch);
                        break;
                    case '{':
                    case '[':
                        sb.Append(ch);
                        if (i + 1 < rawJson.Length && rawJson[i + 1] != '}' && rawJson[i + 1] != ']')
                        {
                            indent++;
                            sb.AppendLine();
                            sb.Append(' ', indent * 2);
                        }
                        break;
                    case '}':
                    case ']':
                        if (i > 0 && rawJson[i - 1] != '{' && rawJson[i - 1] != '[')
                        {
                            indent = Math.Max(0, indent - 1);
                            sb.AppendLine();
                            sb.Append(' ', indent * 2);
                        }
                        sb.Append(ch);
                        break;
                    case ',':
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(' ', indent * 2);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(ch))
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }

            return sb.ToString();
        }
    }
}

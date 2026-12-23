using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// The live/other decision and member labels follow Asasfans Next's
    /// presentation rules. The bot that publishes the feed leaves non-live
    /// programmes in the calendar, so classification happens here.
    /// </summary>
    internal static class EventClassifier
    {
        private static readonly string[] LiveKeywords =
        {
            "直播", "开播", "live", "突击", "2d", "节目", "综艺", "线下",
            "歌会", "歌杂", "杂谈", "电台", "联动", "游戏", "演唱会",
            "birthday live", "sing"
        };

        private static readonly string[] NonLiveKeywords =
        {
            "投稿", "翻唱发布", "周边", "纪念", "生日", "周年", "首发"
        };

        private sealed class MemberAlias
        {
            public string Name;
            public string[] Aliases;
        }

        // Ordered exactly like Asasfans Next's filter list.
        private static readonly MemberAlias[] MemberAliases =
        {
            new MemberAlias { Name = "贝拉", Aliases = new[] { "贝拉", "bella" } },
            new MemberAlias { Name = "嘉然", Aliases = new[] { "嘉然", "diana" } },
            new MemberAlias { Name = "乃琳", Aliases = new[] { "乃琳", "eileen" } },
            new MemberAlias { Name = "心宜", Aliases = new[] { "心宜", "fiona" } },
            new MemberAlias { Name = "思诺", Aliases = new[] { "思诺", "gladys" } },
            new MemberAlias { Name = "A-SOUL", Aliases = new[] { "a-soul", "asoul", "一个魂" } }
        };

        internal static readonly string[] AllMembers =
        {
            "贝拉", "嘉然", "乃琳", "心宜", "思诺", "A-SOUL"
        };

        private static readonly Regex LiveRoomPattern = new Regex(
            @"https?://live\.bilibili\.com/(?:h5/)?(\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex LiveRoomIdPattern = new Regex(
            @"^/+(?:h5/)?(\d+)/*$",
            RegexOptions.CultureInvariant);

        private static readonly Regex BilibiliDetailPattern = new Regex(
            @"https?://(?:www\.|m\.|t\.)?bilibili\.com/(?:opus|dynamic|video)/[A-Za-z0-9]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static void Classify(LiveEvent item)
        {
            if (item == null) return;

            item.Members = Members(item);
            item.RoomUrl = ResolveRoomUrl(item);

            if (item.Cancelled || item.AllDay)
            {
                item.Kind = EventKind.Other;
                return;
            }
            if (IsLiveBilibili(item.Url))
            {
                item.Kind = EventKind.Live;
                return;
            }

            string text = (item.Title + " " + item.Location + " " +
                string.Join(" ", item.Categories.ToArray())).ToLowerInvariant();
            for (int i = 0; i < LiveKeywords.Length; i++)
            {
                if (text.IndexOf(LiveKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    item.Kind = EventKind.Live;
                    return;
                }
            }
            for (int i = 0; i < NonLiveKeywords.Length; i++)
            {
                if (text.IndexOf(NonLiveKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    item.Kind = EventKind.Other;
                    return;
                }
            }
            // An unlabelled timed entry on this calendar is a broadcast.
            item.Kind = EventKind.Live;
        }

        public static List<string> Members(LiveEvent item)
        {
            List<string> result = new List<string>();
            if (item == null) return result;
            string text = (item.Title + " " + item.Location + " " + item.Description + " " +
                string.Join(" ", item.Categories.ToArray())).ToLowerInvariant();
            for (int i = 0; i < MemberAliases.Length; i++)
            {
                MemberAlias entry = MemberAliases[i];
                for (int j = 0; j < entry.Aliases.Length; j++)
                {
                    if (text.IndexOf(entry.Aliases[j], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.Add(entry.Name);
                        break;
                    }
                }
            }
            return result;
        }

        public static string ResolveRoomUrl(LiveEvent item)
        {
            if (item == null) return null;
            string fromUrl = NormalizeLiveRoom(item.Url);
            if (fromUrl != null) return fromUrl;

            if (!string.IsNullOrEmpty(item.Description))
            {
                Match match = LiveRoomPattern.Match(item.Description);
                if (match.Success)
                {
                    return "https://live.bilibili.com/" + match.Groups[1].Value;
                }
            }
            return null;
        }

        private static string NormalizeLiveRoom(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return null;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (!uri.Host.ToLowerInvariant().Contains("live.bilibili.com")) return null;
            Match match = LiveRoomIdPattern.Match(uri.AbsolutePath);
            if (match.Success)
            {
                return "https://live.bilibili.com/" + match.Groups[1].Value;
            }
            return uri.AbsoluteUri;
        }

        public static bool IsLiveBilibili(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            return uri.Host.ToLowerInvariant().Contains("live.bilibili.com");
        }

        /// <summary>
        /// A related Bilibili page from the description, used only when the
        /// event has no live room (for example an offline concert).
        /// </summary>
        public static string ResolveDetailUrl(LiveEvent item)
        {
            if (item == null || string.IsNullOrEmpty(item.Description)) return null;
            Match match = BilibiliDetailPattern.Match(item.Description);
            return match.Success ? match.Value : null;
        }

        public static bool IsHttpUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            return string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// Fetches the public A-SOUL calendar exactly like Asasfans Next does:
    /// a credential-free GET of the ICS feed with a conditional request, with
    /// the last good body kept on disk for offline starts.
    /// </summary>
    internal sealed class CalendarFeed
    {
        public const string DefaultUrl = "https://asoul.love/calendar.ics";
        private const int MaxCharacters = 2 * 1024 * 1024;

        private readonly string _icsPath;
        private readonly string _metaPath;
        private readonly string _feedUrl;
        private FeedSnapshot _lastGood;
        private string _etag;
        private string _lastModified;

        public CalendarFeed(string dataDir, string feedUrl)
        {
            _icsPath = Path.Combine(dataDir, "calendar.ics");
            _metaPath = Path.Combine(dataDir, "calendar.meta");
            _feedUrl = feedUrl;
        }

        public string FeedUrl
        {
            get { return _feedUrl; }
        }

        public FeedSnapshot LoadCache()
        {
            if (_lastGood != null) return _lastGood;
            try
            {
                if (!File.Exists(_icsPath)) return null;
                string body = File.ReadAllText(_icsPath, Encoding.UTF8);
                if (body.Length == 0 || body.Length > MaxCharacters) return null;
                List<LiveEvent> events = ParseAndClassify(body);
                Dictionary<string, string> meta = ReadMeta();
                DateTime fetchedAt = File.GetLastWriteTimeUtc(_icsPath);
                string value;
                DateTime parsed;
                if (meta.TryGetValue("fetchedAt", out value) &&
                    DateTime.TryParse(value, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out parsed))
                {
                    fetchedAt = parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
                }
                string etag;
                string lastModified;
                meta.TryGetValue("etag", out etag);
                meta.TryGetValue("lastModified", out lastModified);
                _etag = etag;
                _lastModified = lastModified;
                _lastGood = new FeedSnapshot
                {
                    Events = events,
                    FetchedAtUtc = fetchedAt,
                    FromCache = true,
                    Stale = true,
                    SourceUrl = _feedUrl
                };
                AppLog.Write("已载入本地缓存：" + events.Count + " 个日程，更新于 " +
                    fetchedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                return _lastGood;
            }
            catch (Exception ex)
            {
                AppLog.Error("读取本地日程缓存失败", ex);
                return null;
            }
        }

        public FeedSnapshot Refresh(bool force)
        {
            FeedSnapshot cache = _lastGood ?? LoadCache();
            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(_feedUrl);
                request.Method = "GET";
                request.UserAgent = "asasfans-live-reminder/1.0 (Asasfans Next)";
                request.Accept = "text/calendar, text/plain, */*";
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                request.AllowAutoRedirect = true;
                request.MaximumAutomaticRedirections = 5;
                request.KeepAlive = false;
                request.Timeout = 20000;
                request.ReadWriteTimeout = 20000;

                if (!string.IsNullOrEmpty(_etag))
                {
                    try { request.Headers[HttpRequestHeader.IfNoneMatch] = _etag; }
                    catch { }
                }
                if (!string.IsNullOrEmpty(_lastModified))
                {
                    DateTime since;
                    if (DateTime.TryParse(_lastModified, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out since))
                    {
                        request.IfModifiedSince = since;
                    }
                }

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    if (status == 304)
                    {
                        return MarkNotModified(cache);
                    }
                    string body = ReadBody(response);
                    List<LiveEvent> events = ParseAndClassify(body);
                    DateTime now = DateTime.UtcNow;
                    _etag = response.Headers["ETag"];
                    _lastModified = response.Headers["Last-Modified"];
                    FeedSnapshot snapshot = new FeedSnapshot
                    {
                        Events = events,
                        FetchedAtUtc = now,
                        FromCache = false,
                        Stale = false,
                        SourceUrl = _feedUrl
                    };
                    _lastGood = snapshot;
                    SaveCache(body, now);
                    AppLog.Write("日程已更新：" + events.Count + " 个日程，其中 " +
                        snapshot.LiveCount + " 场直播");
                    return snapshot;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response != null && (int)response.StatusCode == 304)
                {
                    return MarkNotModified(cache);
                }
                return Fallback(cache, Describe(ex));
            }
            catch (Exception ex)
            {
                return Fallback(cache, Describe(ex));
            }
        }

        private FeedSnapshot MarkNotModified(FeedSnapshot cache)
        {
            if (cache == null)
            {
                return new FeedSnapshot
                {
                    Events = new List<LiveEvent>(),
                    FetchedAtUtc = DateTime.UtcNow,
                    Stale = true,
                    Error = "服务器返回 304，但没有本地缓存",
                    SourceUrl = _feedUrl
                };
            }
            // Publish a fresh snapshot instead of mutating an object the UI
            // may still be reading.
            FeedSnapshot copy = new FeedSnapshot
            {
                Events = cache.Events,
                FetchedAtUtc = DateTime.UtcNow,
                FromCache = true,
                Stale = false,
                Error = null,
                SourceUrl = _feedUrl
            };
            _lastGood = copy;
            SaveMeta();
            AppLog.Write("日程未变化（304），继续使用缓存");
            return copy;
        }

        private FeedSnapshot Fallback(FeedSnapshot cache, string error)
        {
            AppLog.Write("更新日程失败：" + error);
            if (cache == null)
            {
                return new FeedSnapshot
                {
                    Events = new List<LiveEvent>(),
                    FetchedAtUtc = DateTime.UtcNow,
                    Stale = true,
                    Error = error,
                    SourceUrl = _feedUrl
                };
            }
            return new FeedSnapshot
            {
                Events = cache.Events,
                FetchedAtUtc = cache.FetchedAtUtc,
                FromCache = true,
                Stale = true,
                Error = error,
                SourceUrl = _feedUrl
            };
        }

        private static List<LiveEvent> ParseAndClassify(string body)
        {
            List<LiveEvent> events = IcsParser.Parse(body);
            for (int i = 0; i < events.Count; i++)
            {
                EventClassifier.Classify(events[i]);
            }
            return events;
        }

        private static string ReadBody(HttpWebResponse response)
        {
            if (response.ContentLength > MaxCharacters)
            {
                throw new FormatException("日历内容过大");
            }
            using (Stream stream = response.GetResponseStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                StringBuilder builder = new StringBuilder();
                char[] buffer = new char[8192];
                int read;
                while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    builder.Append(buffer, 0, read);
                    if (builder.Length > MaxCharacters)
                    {
                        throw new FormatException("日历内容过大");
                    }
                }
                return builder.ToString();
            }
        }

        private void SaveCache(string body, DateTime fetchedAt)
        {
            try
            {
                string temp = _icsPath + ".tmp";
                File.WriteAllText(temp, body, new UTF8Encoding(false));
                if (File.Exists(_icsPath))
                {
                    try { File.Replace(temp, _icsPath, null); }
                    catch
                    {
                        File.Copy(temp, _icsPath, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, _icsPath);
                }
                SaveMeta();
            }
            catch (Exception ex)
            {
                // A storage failure must not erase a good network response.
                AppLog.Error("保存日程缓存失败", ex);
            }
        }

        private void SaveMeta()
        {
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("etag=").Append(Clean(_etag)).Append('\n');
                builder.Append("lastModified=").Append(Clean(_lastModified)).Append('\n');
                builder.Append("fetchedAt=").Append(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
                string temp = _metaPath + ".tmp";
                File.WriteAllText(temp, builder.ToString(), new UTF8Encoding(false));
                if (File.Exists(_metaPath))
                {
                    try { File.Replace(temp, _metaPath, null); }
                    catch
                    {
                        File.Copy(temp, _metaPath, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, _metaPath);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("保存日程元数据失败", ex);
            }
        }

        private Dictionary<string, string> ReadMeta()
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(_metaPath)) return result;
                string[] lines = File.ReadAllLines(_metaPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    int equals = lines[i].IndexOf('=');
                    if (equals <= 0) continue;
                    result[lines[i].Substring(0, equals).Trim()] = lines[i].Substring(equals + 1).Trim();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("读取日程元数据失败", ex);
            }
            return result;
        }

        private static string Clean(string value)
        {
            if (value == null) return "";
            return value.Replace("\r", "").Replace("\n", "");
        }

        private static string Describe(Exception ex)
        {
            WebException web = ex as WebException;
            if (web != null)
            {
                HttpWebResponse response = web.Response as HttpWebResponse;
                if (response != null)
                {
                    return "服务器返回 HTTP " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
                }
                switch (web.Status)
                {
                    case WebExceptionStatus.Timeout:
                        return "连接超时";
                    case WebExceptionStatus.NameResolutionFailure:
                        return "无法解析域名 asoul.love";
                    case WebExceptionStatus.ConnectFailure:
                        return "无法连接服务器";
                    case WebExceptionStatus.TrustFailure:
                        return "服务器证书校验失败";
                    case WebExceptionStatus.SecureChannelFailure:
                        return "TLS 握手失败";
                    case WebExceptionStatus.ProxyNameResolutionFailure:
                        return "代理服务器无法解析";
                    case WebExceptionStatus.ConnectionClosed:
                        return "连接被服务器关闭";
                    default:
                        return web.Message;
                }
            }
            if (ex is FormatException)
            {
                return "日程格式错误：" + ex.Message;
            }
            return ex.Message;
        }

        static CalendarFeed()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                ServicePointManager.Expect100Continue = false;
            }
            catch
            {
                // Older runtimes may reject the flag; the default protocol still
                // applies and the request will report a clear TLS error.
            }
        }
    }
}

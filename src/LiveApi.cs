using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace AsasfansLiveReminder
{
    internal sealed class LiveInfo
    {
        public long RoomId;
        public int LiveStatus;
        public DateTime LiveStartUtc = DateTime.MinValue;
        public string Title = "";
        public long Online;

        public bool IsLive
        {
            get { return LiveStatus == 1; }
        }
    }

    internal sealed class LiveFetchResult
    {
        public LiveInfo Info;
        public string Error;
        public bool Blocked;
    }

    /// <summary>
    /// Public Bilibili room status endpoint. The 24-hour recording a room may
    /// play is status 2 ("round play"); only status 1 is a real broadcast.
    /// </summary>
    internal static class LiveApi
    {
        public const string DefaultBase = "https://api.live.bilibili.com/room/v1/Room/get_info";

        public static LiveFetchResult Fetch(string apiBase, long roomId)
        {
            LiveFetchResult result = new LiveFetchResult();
            try
            {
                string separator = apiBase.IndexOf('?') >= 0 ? "&" : "?";
                string url = apiBase + separator + "room_id=" +
                    roomId.ToString(CultureInfo.InvariantCulture);

                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                    "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";
                request.Referer = "https://live.bilibili.com/";
                request.Accept = "application/json, text/plain, */*";
                try { request.Headers[HttpRequestHeader.AcceptLanguage] = "zh-CN,zh;q=0.9"; }
                catch { }
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                request.AllowAutoRedirect = true;
                request.KeepAlive = false;
                request.Timeout = 10000;
                request.ReadWriteTimeout = 10000;

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    string body = ReadBody(response);
                    result.Info = Parse(body, roomId);
                    return result;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response != null)
                {
                    int status = (int)response.StatusCode;
                    if (status == 412 || status == 429 || status == 403)
                    {
                        result.Blocked = true;
                        result.Error = "B 站接口限流或拒绝（HTTP " +
                            status.ToString(CultureInfo.InvariantCulture) + "）";
                        return result;
                    }
                    result.Error = "B 站接口返回 HTTP " +
                        status.ToString(CultureInfo.InvariantCulture);
                    return result;
                }
                if (ex.Status == WebExceptionStatus.Timeout)
                {
                    result.Error = "直播间状态请求超时";
                    return result;
                }
                if (ex.Status == WebExceptionStatus.NameResolutionFailure)
                {
                    result.Error = "无法解析 api.live.bilibili.com";
                    return result;
                }
                result.Error = "直播间状态请求失败：" + ex.Message;
                return result;
            }
            catch (FormatException ex)
            {
                result.Error = "直播间状态解析失败：" + ex.Message;
                if (ex.Message.IndexOf("-412", StringComparison.Ordinal) >= 0 ||
                    ex.Message.IndexOf("-429", StringComparison.Ordinal) >= 0 ||
                    ex.Message.IndexOf("-352", StringComparison.Ordinal) >= 0)
                {
                    result.Blocked = true;
                }
                return result;
            }
            catch (Exception ex)
            {
                result.Error = "直播间状态请求失败：" + ex.Message;
                return result;
            }
        }

        /// <summary>Parsed separately so the JSON shape is unit-testable.</summary>
        public static LiveInfo Parse(string json, long expectedRoomId)
        {
            if (string.IsNullOrEmpty(json)) throw new FormatException("空的直播间响应");
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 256 * 1024;
            LiveApiResponse response = serializer.Deserialize<LiveApiResponse>(json);
            if (response == null) throw new FormatException("无法解析直播间响应");
            if (response.code != 0)
            {
                throw new FormatException("B 站接口返回 code=" +
                    response.code.ToString(CultureInfo.InvariantCulture) +
                    (string.IsNullOrEmpty(response.message) ? "" : " " + response.message));
            }
            if (response.data == null) throw new FormatException("直播间响应没有 data");

            LiveInfo info = new LiveInfo();
            info.RoomId = response.data.room_id > 0 ? response.data.room_id : expectedRoomId;
            info.LiveStatus = response.data.live_status;
            info.Title = (response.data.title ?? "").Trim();
            info.Online = response.data.online;
            info.LiveStartUtc = ParseLiveTime(response.data.live_time);
            return info;
        }

        private static DateTime ParseLiveTime(string value)
        {
            if (string.IsNullOrEmpty(value)) return DateTime.MinValue;
            DateTime wall;
            if (!DateTime.TryParseExact(
                value.Trim(),
                "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out wall))
            {
                return DateTime.MinValue;
            }
            if (wall.Year < 2000) return DateTime.MinValue;
            return TimeUtil.WallTimeToUtc(wall);
        }

        private static string ReadBody(HttpWebResponse response)
        {
            if (response.ContentLength > 256 * 1024)
            {
                throw new FormatException("直播间响应过大");
            }
            using (Stream stream = response.GetResponseStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                StringBuilder builder = new StringBuilder();
                char[] buffer = new char[4096];
                int read;
                while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    builder.Append(buffer, 0, read);
                    if (builder.Length > 256 * 1024)
                    {
                        throw new FormatException("直播间响应过大");
                    }
                }
                return builder.ToString();
            }
        }

        static LiveApi()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                ServicePointManager.Expect100Continue = false;
            }
            catch
            {
            }
        }
    }

    public sealed class LiveApiResponse
    {
        public int code;
        public string message;
        public LiveApiData data;
    }

    public sealed class LiveApiData
    {
        public long room_id;
        public int live_status;
        public string live_time;
        public string title;
        public long online;
    }
}

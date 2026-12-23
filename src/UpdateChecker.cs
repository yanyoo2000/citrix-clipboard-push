using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace CitrixSyncClipboard
{
    public sealed class UpdateCheckResult
    {
        public bool Success;
        public bool HasUpdate;
        public string LatestVersion;
        public string DownloadUrl;
        public string ReleaseNotes;
        public string ErrorMessage;
    }

    public static class UpdateChecker
    {
        public const string CurrentVersion = "1.0.0";
        public const string ReleasesApiUrl = "https://api.github.com/repos/yanyoo2000/citrix-clipboard-push/releases/latest";
        public const string ReleasesLatestWebUrl = "https://github.com/yanyoo2000/citrix-clipboard-push/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/yanyoo2000/citrix-clipboard-push/releases";

        private static HttpWebRequest CreateSystemProxyRequest(string url, int timeoutMs)
        {
            // 显式启用 TLS 1.2（3072），兼容 .NET Framework 4.x 默认安全协议设置
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch
            {
            }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "citrix-clipboard-push/" + CurrentVersion;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;

            // 实时读取 Windows 操作系统当前代理配置（支持 VPN / 系统代理动态切换）
            try
            {
                IWebProxy sysProxy = WebRequest.GetSystemWebProxy();
                if (sysProxy != null)
                {
                    sysProxy.Credentials = CredentialCache.DefaultCredentials;
                    req.Proxy = sysProxy;
                }
            }
            catch
            {
            }

            return req;
        }

        public static UpdateCheckResult CheckLatestRelease(int timeoutMs)
        {
            UpdateCheckResult res = new UpdateCheckResult();
            res.DownloadUrl = ReleasesPageUrl;

            try
            {
                HttpWebRequest req = CreateSystemProxyRequest(ReleasesApiUrl, timeoutMs);
                req.Accept = "application/vnd.github+json";
                req.AllowAutoRedirect = true;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string json = reader.ReadToEnd();
                    return ParseReleaseJson(json, CurrentVersion);
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse errResp = wex.Response as HttpWebResponse;
                if (errResp != null && errResp.StatusCode == HttpStatusCode.NotFound)
                {
                    // 仓库尚未发布任何 Release，按当前已是最新版处理
                    res.Success = true;
                    res.HasUpdate = false;
                    res.LatestVersion = CurrentVersion;
                    res.DownloadUrl = ReleasesPageUrl;
                    return res;
                }

                // 共享 VPN 出口 IP 容易命中 api.github.com 匿名 60 次/小时限流（403/429），
                // 自动回退到 github.com/releases/latest 重定向探测（不受 API 限流影响）
                if (errResp != null && ((int)errResp.StatusCode == 403 || (int)errResp.StatusCode == 429))
                {
                    UpdateCheckResult fallback = CheckLatestViaWebRedirect(timeoutMs);
                    if (fallback.Success)
                    {
                        return fallback;
                    }
                }

                res.Success = false;
                res.ErrorMessage = errResp != null
                    ? string.Format("请求失败 (HTTP {0})", (int)errResp.StatusCode)
                    : "无法连接 GitHub（请检查网络或代理）";
                return res;
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.ErrorMessage = "检查更新失败：" + ex.Message;
                return res;
            }
        }

        private static UpdateCheckResult CheckLatestViaWebRedirect(int timeoutMs)
        {
            UpdateCheckResult res = new UpdateCheckResult();
            res.DownloadUrl = ReleasesPageUrl;
            try
            {
                HttpWebRequest req = CreateSystemProxyRequest(ReleasesLatestWebUrl, timeoutMs);
                req.AllowAutoRedirect = false;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string loc = resp.Headers["Location"];
                    return ParseReleaseRedirectLocation(loc, CurrentVersion);
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse errResp = wex.Response as HttpWebResponse;
                if (errResp != null)
                {
                    string loc = errResp.Headers["Location"];
                    if (!string.IsNullOrEmpty(loc))
                    {
                        return ParseReleaseRedirectLocation(loc, CurrentVersion);
                    }
                }
                res.Success = false;
                res.ErrorMessage = "无法连接 GitHub（请检查网络或代理）";
                return res;
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.ErrorMessage = "检查更新失败：" + ex.Message;
                return res;
            }
        }

        public static UpdateCheckResult ParseReleaseRedirectLocation(string location, string currentVersion)
        {
            UpdateCheckResult res = new UpdateCheckResult();
            res.DownloadUrl = ReleasesPageUrl;
            if (string.IsNullOrEmpty(location))
            {
                res.Success = false;
                res.ErrorMessage = "未获取到版本跳转地址";
                return res;
            }

            const string marker = "/releases/tag/";
            int idx = location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                // 跳转到 /releases 说明仓库尚未发布任何 Release
                res.Success = true;
                res.HasUpdate = false;
                res.LatestVersion = currentVersion;
                res.DownloadUrl = ReleasesPageUrl;
                return res;
            }

            string tag = location.Substring(idx + marker.Length);
            int cut = tag.IndexOfAny(new char[] { '?', '#', '/' });
            if (cut >= 0)
            {
                tag = tag.Substring(0, cut);
            }
            tag = Uri.UnescapeDataString(tag);

            string normalized = NormalizeVersionText(tag);
            if (string.IsNullOrEmpty(normalized))
            {
                res.Success = false;
                res.ErrorMessage = "未解析到有效版本号";
                return res;
            }

            res.Success = true;
            res.LatestVersion = normalized;
            res.DownloadUrl = location.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? location
                : "https://github.com" + location;
            res.ReleaseNotes = string.Empty;
            res.HasUpdate = CompareVersions(normalized, currentVersion) > 0;
            return res;
        }

        public static UpdateCheckResult ParseReleaseJson(string json, string currentVersion)
        {
            UpdateCheckResult res = new UpdateCheckResult();
            res.DownloadUrl = ReleasesPageUrl;

            if (string.IsNullOrEmpty(json))
            {
                res.Success = false;
                res.ErrorMessage = "更新服务返回空内容";
                return res;
            }

            Dictionary<string, string> fields = ExtractTopLevelJsonStrings(json);
            string tagName;
            fields.TryGetValue("tag_name", out tagName);
            string htmlUrl;
            fields.TryGetValue("html_url", out htmlUrl);
            string body;
            fields.TryGetValue("body", out body);

            string normalizedLatest = NormalizeVersionText(tagName);
            if (string.IsNullOrEmpty(normalizedLatest))
            {
                res.Success = false;
                res.ErrorMessage = "未解析到有效版本号";
                return res;
            }

            res.Success = true;
            res.LatestVersion = normalizedLatest;
            res.DownloadUrl = !string.IsNullOrEmpty(htmlUrl) ? htmlUrl : ReleasesPageUrl;
            res.ReleaseNotes = FormatReleaseNotes(body);
            res.HasUpdate = CompareVersions(normalizedLatest, currentVersion) > 0;
            return res;
        }

        public static string NormalizeVersionText(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }
            string s = raw.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(1).Trim();
            }
            return s;
        }

        public static int CompareVersions(string left, string right)
        {
            int[] a = ParseVersionParts(left);
            int[] b = ParseVersionParts(right);
            int len = a.Length > b.Length ? a.Length : b.Length;
            for (int i = 0; i < len; i++)
            {
                int av = i < a.Length ? a[i] : 0;
                int bv = i < b.Length ? b[i] : 0;
                if (av != bv)
                {
                    return av > bv ? 1 : -1;
                }
            }
            return 0;
        }

        private static int[] ParseVersionParts(string version)
        {
            string s = NormalizeVersionText(version);
            int dash = s.IndexOf('-');
            if (dash >= 0)
            {
                s = s.Substring(0, dash);
            }
            string[] tokens = s.Split('.');
            List<int> parts = new List<int>();
            for (int i = 0; i < tokens.Length; i++)
            {
                int val;
                if (int.TryParse(tokens[i].Trim(), out val))
                {
                    parts.Add(val);
                }
                else
                {
                    parts.Add(0);
                }
            }
            return parts.ToArray();
        }

        private static string FormatReleaseNotes(string body)
        {
            if (string.IsNullOrEmpty(body))
            {
                return string.Empty;
            }
            string[] lines = body.Replace("\r\n", "\n").Split('\n');
            List<string> kept = new List<string>();
            for (int i = 0; i < lines.Length && kept.Count < 4; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                while (line.StartsWith("#", StringComparison.Ordinal))
                {
                    line = line.Substring(1).TrimStart();
                }
                if (line.Length == 0)
                {
                    continue;
                }
                kept.Add(line);
            }
            string summary = string.Join(Environment.NewLine, kept.ToArray());
            if (summary.Length > 240)
            {
                summary = summary.Substring(0, 237) + "...";
            }
            return summary;
        }

        /// <summary>
        /// 轻量提取 JSON 顶层（depth == 1）的字符串键值对，零外部依赖且不受嵌套对象同名键干扰。
        /// </summary>
        private static Dictionary<string, string> ExtractTopLevelJsonStrings(string json)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            int len = json.Length;
            int idx = 0;
            int depth = 0;
            bool inArray = false;
            int arrayDepth = 0;

            while (idx < len)
            {
                char ch = json[idx];
                if (ch == '{')
                {
                    depth++;
                    idx++;
                }
                else if (ch == '}')
                {
                    depth--;
                    idx++;
                }
                else if (ch == '[')
                {
                    arrayDepth++;
                    inArray = arrayDepth > 0;
                    idx++;
                }
                else if (ch == ']')
                {
                    if (arrayDepth > 0) arrayDepth--;
                    inArray = arrayDepth > 0;
                    idx++;
                }
                else if (ch == '"')
                {
                    string str = ReadJsonString(json, ref idx);
                    if (depth == 1 && !inArray)
                    {
                        SkipWhitespace(json, ref idx);
                        if (idx < len && json[idx] == ':')
                        {
                            idx++;
                            SkipWhitespace(json, ref idx);
                            if (idx < len && json[idx] == '"')
                            {
                                string val = ReadJsonString(json, ref idx);
                                if (!result.ContainsKey(str))
                                {
                                    result[str] = val;
                                }
                            }
                        }
                    }
                }
                else
                {
                    idx++;
                }
            }

            return result;
        }

        private static void SkipWhitespace(string s, ref int idx)
        {
            while (idx < s.Length && char.IsWhiteSpace(s[idx]))
            {
                idx++;
            }
        }

        private static string ReadJsonString(string s, ref int idx)
        {
            StringBuilder sb = new StringBuilder();
            if (idx < s.Length && s[idx] == '"')
            {
                idx++;
            }
            while (idx < s.Length)
            {
                char ch = s[idx++];
                if (ch == '"')
                {
                    break;
                }
                if (ch == '\\' && idx < s.Length)
                {
                    char esc = s[idx++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (idx + 4 <= s.Length)
                            {
                                string hex = s.Substring(idx, 4);
                                int code;
                                if (int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out code))
                                {
                                    sb.Append((char)code);
                                    idx += 4;
                                }
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }
}

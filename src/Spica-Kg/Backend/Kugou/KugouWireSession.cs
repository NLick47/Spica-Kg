using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpicaKg.Backend.Kugou;

internal enum WireSign
{
    Default,
    Web,
    V5,
    None,
}


internal sealed class WireRequest
{
    public string Method = "GET";
    public string Base = KugouProtocol.Gateway;
    public string Path = "";
    public string? Router;
    public readonly List<(string Key, string Value)> Params = new();
    public readonly List<(string Key, string Value)> Headers = new();
    public string? Body;
    public WireSign Sign = WireSign.Default;
    public bool ClearDefaults { get; set; }
}



internal sealed class KugouWireSession : IDisposable
{
    private readonly HttpClient _http;
    private string _userId = "0";
    private string _token = "";
    private string _t1 = "";
    private readonly string _guid;
    private readonly string _mac;
    private readonly string _dev;

    
    public KugouWireSession(string stateJson)
    {
        string userId = "", token = "", t1 = "", guid = "", mac = "", dev = "";
        try
        {
            using var document = JsonDocument.Parse(stateJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    string text = KugouProtocol.ValueText(property.Value);
                    switch (property.Name)
                    {
                        case "userid": userId = text; break;
                        case "token": token = text; break;
                        case "t1": t1 = text; break;
                        case "guid": guid = text; break;
                        case "mac": mac = text; break;
                        case "dev": dev = text; break;
                    }
                }
            }
        }
        catch (JsonException)
        {
            
        }
        _userId = userId.Length > 0 ? userId : "0";
        _token = token;
        _t1 = t1;
        _guid = guid.Length > 0 ? guid : Convert.ToHexString(KugouProtocol.RandomBytes(16)).ToLowerInvariant();
        _mac = mac.Length > 0 ? mac : Convert.ToHexString(KugouProtocol.RandomBytes(16)).ToLowerInvariant();
        _dev = dev.Length > 0 ? dev : KugouProtocol.RandomString(16);

        _http = CreateHttpClient();
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = true,
            ConnectCallback = ConnectAsync,
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
    }

    public void Dispose() => _http.Dispose();

    
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        string host = context.DnsEndPoint.Host;
        int port = context.DnsEndPoint.Port;
        if (IPAddress.TryParse(host, out var literal))
        {
            var socket = new Socket(literal.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(literal, port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        IPAddress[] addresses = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, ct).ConfigureAwait(false);
        Exception? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                last = ex;
                ct.ThrowIfCancellationRequested();
            }
        }
        throw last ?? new HttpRequestException($"no IPv4 address for {host}");
    }

    

    public string StateJson() => KugouJson.Build(writer =>
    {
        writer.WriteStartObject();
        writer.WriteString("userid", _userId);
        writer.WriteString("token", _token);
        writer.WriteString("t1", _t1);
        writer.WriteString("guid", _guid);
        writer.WriteString("mac", _mac);
        writer.WriteString("dev", _dev);
        writer.WriteEndObject();
    });

    

    
    public JsonDocument QrKey()
    {
        var request = new WireRequest
        {
            Base = KugouProtocol.WebHost,
            Path = "/v2/qrcode",
            Sign = WireSign.Web,
        };
        request.Params.Add(("appid", "1001"));
        request.Params.Add(("clientver", "11040"));
        request.Params.Add(("type", "1"));
        request.Params.Add(("plat", "4"));
        request.Params.Add(("srcappid", "2919"));
        request.Params.Add(("qrcode_txt", KugouProtocol.QrText));

        JsonDocument response = Send(request);
        string key = "";
        var root = response.RootElement;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("qrcode", out var qrcode) && qrcode.ValueKind == JsonValueKind.String)
        {
            key = qrcode.GetString() ?? "";
        }
        if (key.Length == 0) return response;

        string json;
        try
        {
            var (size, modules) = KugouProtocol.QrMatrix(KugouProtocol.QrText + "qrcode=" + key);
            json = KugouJson.Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("key", key);
                writer.WriteNumber("size", size);
                writer.WriteString("modules", modules);
                writer.WriteEndObject();
            });
        }
        catch
        {
            response.Dispose();
            throw;
        }
        response.Dispose();
        return JsonDocument.Parse(json);
    }

    
    
    
    
    public JsonDocument QrStatus(string key)
    {
        var request = new WireRequest
        {
            Base = KugouProtocol.WebHost,
            Path = "/v2/get_userinfo_qrcode",
            Sign = WireSign.Web,
        };
        request.Params.Add(("plat", "4"));
        request.Params.Add(("appid", KugouProtocol.AppId));
        request.Params.Add(("srcappid", "2919"));
        request.Params.Add(("qrcode", key));

        JsonDocument response = Send(request);
        var root = response.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("status", out var statusValue)
            || !statusValue.TryGetInt32(out int status) || status != 4)
        {
            return response;
        }

        string token = "";
        if (data.TryGetProperty("token", out var tokenValue) && tokenValue.ValueKind == JsonValueKind.String)
            token = tokenValue.GetString() ?? "";
        if (token.Length > 0)
        {
            _token = token;
            _t1 = "";
            if (data.TryGetProperty("userid", out var userIdValue))
            {
                string userId = KugouProtocol.ValueText(userIdValue);
                if (userId.Length > 0) _userId = userId;
            }
            try
            {
                using var ignored = Refresh();
            }
            catch (BackendException)
            {
                
            }
        }
        return response;
    }

    public JsonDocument Refresh()
    {
        if (_token.Length == 0 || _userId == "0") throw new BackendException("no session");
        long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string t1 = KugouProtocol.T1(_t1, ms);
        string t2 = KugouProtocol.T2(_guid, _mac, _dev, ms);
        string p3 = KugouProtocol.P3Encrypt(ms, _token);
        var (paramsEnc, aesKey) = KugouProtocol.AesEncryptRandom("{}");
        string pkJson = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("clienttime_ms", ms);
            writer.WriteString("key", aesKey);
            writer.WriteEndObject();
        });
        string pk = KugouProtocol.RsaEncryptRaw(Encoding.UTF8.GetBytes(pkJson)).ToUpperInvariant();

        string body = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("dfid", "-");
            writer.WriteString("p3", p3);
            writer.WriteNumber("plat", 1);
            writer.WriteString("t1", t1);
            writer.WriteString("t2", t2);
            writer.WriteString("t3", KugouProtocol.T3);
            writer.WriteString("pk", pk);
            writer.WriteString("params", paramsEnc);
            writer.WriteString("userid", _userId);
            writer.WriteNumber("clienttime_ms", ms);
            writer.WriteString("dev", _dev);
            writer.WriteEndObject();
        });

        var request = new WireRequest
        {
            Method = "POST",
            Base = KugouProtocol.LoginHost,
            Path = "/v5/login_by_token",
            Router = KugouProtocol.LoginRouter,
            Body = body,
        };
        return FinishAuth(Send(request), aesKey);
    }

    
    internal JsonDocument FinishAuth(JsonDocument response, string aesKey)
    {
        var root = response.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("status", out var status) || !status.TryGetInt32(out int statusNumber) || statusNumber != 1
            || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return response;
        }

        JsonDocument? merged = null;
        try
        {
            if (data.TryGetProperty("secu_params", out var secu) && secu.ValueKind == JsonValueKind.String)
            {
                string? plain = KugouProtocol.TryAesDecryptRandom(secu.GetString() ?? "", aesKey);
                if (plain is not null)
                {
                    try
                    {
                        using var extra = JsonDocument.Parse(plain);
                        if (extra.RootElement.ValueKind == JsonValueKind.Object)
                        {
                            merged = MergeData(response, extra.RootElement);
                        }
                    }
                    catch (JsonException)
                    {
                        
                    }
                }
            }

            JsonDocument target = merged ?? response;
            var finalRoot = target.RootElement;
            if (finalRoot.TryGetProperty("data", out var finalData) && finalData.ValueKind == JsonValueKind.Object)
            {
                if (finalData.TryGetProperty("userid", out var userId))
                {
                    string text = KugouProtocol.ValueText(userId);
                    if (text.Length > 0) _userId = text;
                }
                if (finalData.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String)
                {
                    string text = token.GetString() ?? "";
                    if (text.Length > 0) _token = text;
                }
                if (finalData.TryGetProperty("t1", out var t1)) _t1 = KugouProtocol.ValueText(t1);
            }
            if (merged is not null)
            {
                response.Dispose();
                return merged;
            }
            return response;
        }
        catch
        {
            merged?.Dispose();
            throw;
        }
    }

    
    private static JsonDocument MergeData(JsonDocument response, JsonElement extra)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in response.RootElement.EnumerateObject())
            {
                if (property.Name != "data")
                {
                    property.WriteTo(writer);
                    continue;
                }
                writer.WritePropertyName("data");
                writer.WriteStartObject();
                foreach (var inner in property.Value.EnumerateObject())
                {
                    if (!extra.TryGetProperty(inner.Name, out _)) inner.WriteTo(writer);
                }
                foreach (var added in extra.EnumerateObject())
                {
                    writer.WritePropertyName(added.Name);
                    added.Value.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return JsonDocument.Parse(buffer.WrittenMemory);
    }

    

    public JsonDocument Daily()
    {
        string body = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("platform", "android");
            writer.WriteString("userid", _userId);
            writer.WriteEndObject();
        });
        return Send(new WireRequest
        {
            Method = "POST",
            Path = "/everyday_song_recommend",
            Router = KugouProtocol.DailyRouter,
            Body = body,
        });
    }

    public JsonDocument DeletePlaylist(string listId)
    {
        if (_token.Length == 0 || _userId == "0") throw new BackendException("no session");
        if (!long.TryParse(listId, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long listIdNumber))
            throw new BackendException($"bad listid: {listId}");

        string clienttime = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000).ToString(CultureInfo.InvariantCulture);
        string dataJson = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("listid", listIdNumber);
            writer.WriteNumber("total_ver", 0);
            writer.WriteNumber("type", 1);
            writer.WriteEndObject();
        });
        var (aesStr, aesKey) = KugouProtocol.PlaylistAesEncrypt(dataJson);
        string keyPayload = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("aes", aesKey);
            writer.WriteString("uid", _userId);
            writer.WriteString("token", _token);
            writer.WriteEndObject();
        });
        string p = KugouProtocol.RsaEncryptPkcs1(Encoding.UTF8.GetBytes(keyPayload)).ToUpperInvariant();
        string signKey = KugouProtocol.Md5Str(
            KugouProtocol.AppId + KugouProtocol.LiteSalt + KugouProtocol.ClientVersion + clienttime);

        var request = new WireRequest
        {
            Method = "POST",
            Path = "/v2/delete_list",
            Router = KugouProtocol.DeletePlaylistRouter,
            Body = aesStr,
        };
        request.Params.Add(("clienttime", clienttime));
        request.Params.Add(("key", signKey));
        request.Params.Add(("last_area", "gztx"));
        request.Params.Add(("clientver", KugouProtocol.ClientVersion));
        request.Params.Add(("appid", KugouProtocol.AppId));
        request.Params.Add(("last_time", clienttime));
        request.Params.Add(("p", p));
        return KugouProtocol.PlaylistDecryptResponse(SendRaw(request), aesKey);
    }

    public JsonDocument Request(WireRequest request) => Send(request);

    

    
    private static readonly Lazy<HttpClient> CoverHttp = new(CreateHttpClient);
    private static long _coverTempSeq;

    
    public static void Cover(string url, string path)
    {
        byte[] bytes = Download(url);
        if (!KugouProtocol.IsSupportedCover(bytes))
            throw new BackendException("cover: unsupported image format");

        
        string temp = path + "." + Interlocked.Increment(ref _coverTempSeq).ToString(CultureInfo.InvariantCulture) + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            throw new BackendException($"png write: {ex.Message}");
        }
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            throw new BackendException($"png rename: {ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static byte[] Download(string url)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
        message.Headers.TryAddWithoutValidation("User-Agent", KugouProtocol.UserAgent);
        try
        {
            using var response = CoverHttp.Value.Send(message, HttpCompletionOption.ResponseContentRead);
            int code = (int)response.StatusCode;
            if (code >= 400) throw new BackendException($"http: status code {code}");
            return ReadBody(response);
        }
        catch (BackendException)
        {
            throw;
        }
        catch (Exception ex) when (IsHttpError(ex))
        {
            throw new BackendException($"http: {ex.Message}");
        }
    }

    

    private JsonDocument Send(WireRequest request)
    {
        byte[] bytes = SendRaw(request);
        string text = Encoding.UTF8.GetString(bytes);
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            string preview = text.Length > 200 ? text[..200] : text;
            throw new BackendException($"non-json response: {preview}");
        }
    }

    private byte[] SendRaw(WireRequest request)
    {
        string clienttime = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000).ToString(CultureInfo.InvariantCulture);
        const string dfid = "-";
        string mid = KugouProtocol.CalcMid(dfid);
        string uuid = KugouProtocol.Md5Str(dfid + mid);

        var parameters = new List<(string Key, string Value)>(request.Params.Count + 8);
        parameters.AddRange(request.Params);
        if (!request.ClearDefaults)
        {
            PushDefault(parameters, "appid", KugouProtocol.AppId);
            PushDefault(parameters, "clientver", KugouProtocol.ClientVersion);
            PushDefault(parameters, "dfid", dfid);
            PushDefault(parameters, "mid", mid);
            PushDefault(parameters, "uuid", uuid);
            PushDefault(parameters, "userid", _userId);
            PushDefault(parameters, "clienttime", clienttime);
            if (_token.Length > 0) PushDefault(parameters, "token", _token);
        }

        if (request.Sign == WireSign.V5)
        {
            string? hash = Find(parameters, "hash");
            if (hash is not null)
            {
                string userid = Find(parameters, "userid") ?? "";
                string paramMid = Find(parameters, "mid") ?? mid;
                string key = KugouProtocol.Md5Str(
                    hash + KugouProtocol.V5KeySalt + KugouProtocol.AppId + paramMid + userid);
                parameters.RemoveAll(static p => p.Key == "key");
                parameters.Add(("key", key));
            }
        }

        string body = request.Method == "POST" ? request.Body ?? "" : "";
        string signature = request.Sign switch
        {
            WireSign.None => "",
            WireSign.Web => KugouProtocol.Sign(KugouProtocol.WebSalt, parameters, ""),
            _ => KugouProtocol.Sign(KugouProtocol.LiteSalt, parameters, body),
        };

        var query = new StringBuilder(256);
        foreach (var (key, value) in parameters)
        {
            if (query.Length > 0) query.Append('&');
            query.Append(key).Append('=').Append(KugouProtocol.PercentEncode(value));
        }
        if (signature.Length > 0)
        {
            if (query.Length > 0) query.Append('&');
            query.Append("signature=").Append(signature);
        }

        string url = request.Base.TrimEnd('/') + "/" + request.Path.TrimStart('/') + "?" + query;
        using var message = new HttpRequestMessage(new HttpMethod(request.Method), url);
        if (!string.IsNullOrEmpty(request.Router))
            message.Headers.TryAddWithoutValidation("x-router", request.Router);
        message.Headers.TryAddWithoutValidation("User-Agent", KugouProtocol.UserAgent);
        message.Headers.TryAddWithoutValidation("dfid", dfid);
        message.Headers.TryAddWithoutValidation("mid", mid);
        string? paramTime = Find(parameters, "clienttime");
        if (paramTime is not null) message.Headers.TryAddWithoutValidation("clienttime", paramTime);
        message.Headers.TryAddWithoutValidation("kg-rc", "1");
        message.Headers.TryAddWithoutValidation("kg-thash", "5d816a0");
        message.Headers.TryAddWithoutValidation("kg-rec", "1");
        message.Headers.TryAddWithoutValidation("kg-rf", "B9EDA08A64250DEFFBCADDEE00F8F25F");
        if (_token.Length > 0)
            message.Headers.TryAddWithoutValidation("Cookie", "userid=" + _userId + "; token=" + _token);
        foreach (var (key, value) in request.Headers) message.Headers.TryAddWithoutValidation(key, value);
        if (request.Method == "POST")
        {
            
            message.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        }

        try
        {
            using var response = _http.Send(message, HttpCompletionOption.ResponseContentRead);
            int code = (int)response.StatusCode;
            if (code >= 400) throw new BackendException($"http: status code {code}");
            return ReadBody(response);
        }
        catch (BackendException)
        {
            throw;
        }
        catch (Exception ex) when (IsHttpError(ex))
        {
            throw new BackendException($"http: {ex.Message}");
        }
    }

    private static bool IsHttpError(Exception ex)
        => ex is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException or UriFormatException;

    private static byte[] ReadBody(HttpResponseMessage response)
    {
        using var stream = response.Content.ReadAsStream();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static string? Find(List<(string Key, string Value)> parameters, string key)
    {
        foreach (var (name, value) in parameters)
        {
            if (name == key) return value;
        }
        return null;
    }

    private static void PushDefault(List<(string Key, string Value)> parameters, string key, string value)
    {
        if (Find(parameters, key) is null) parameters.Add((key, value));
    }
}

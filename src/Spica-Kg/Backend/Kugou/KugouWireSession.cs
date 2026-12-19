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
    Register,
    None,
}


internal sealed class WireRequest
{
    public string Method = "GET";
    public string Base = KugouClientProfile.Gateway;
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
    private static readonly Lazy<HttpClient> SharedHttp = new(CreateHttpClient);

    private readonly SemaphoreSlim _requestSlots = new(6, 6);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _stateGate = new();
    private readonly object _lifecycleGate = new();
    private string _userId = "0";
    private string _token = "";
    private string _t1 = "";
    private string _dfid = "-";
    private readonly string _guid;
    private readonly string _uuid;
    private readonly string _mac;
    private readonly string _dev;
    private readonly SemaphoreSlim _deviceGate = new(1, 1);
    private long _deviceRegisterRetryAt;
    private bool _retired;

    public string Mid => KugouProtocol.CalcMid(_guid);

    public string Uuid => _uuid;

    public string Dfid => _dfid;

    
    public KugouWireSession(string stateJson)
    {
        string userId = "", token = "", t1 = "", guid = "", uuid = "", mac = "", dev = "", dfid = "";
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
                        case "uuid": uuid = text; break;
                        case "mac": mac = text; break;
                        case "dev": dev = text; break;
                        case "dfid": dfid = text; break;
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
        _dfid = dfid.Length > 0 ? dfid : "-";
        _guid = guid.Length > 0 ? guid : Convert.ToHexString(KugouProtocol.RandomBytes(16)).ToLowerInvariant();
        _uuid = uuid.Length > 0 ? uuid : _guid;
        _mac = mac.Length > 0 ? mac : Convert.ToHexString(KugouProtocol.RandomBytes(16)).ToLowerInvariant();
        _dev = dev.Length > 0 ? dev : KugouProtocol.RandomString(16);
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = true,
            UseProxy = false,
            ConnectCallback = ConnectAsync,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 16,
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
    }

    public void Dispose()
    {
        lock (_lifecycleGate)
        {
            if (_retired) return;
            _retired = true;
        }
        _lifetime.Cancel();
    }

    private bool IsRetired()
    {
        lock (_lifecycleGate) return _retired;
    }

    private (string UserId, string Token, string T1) SnapshotState()
    {
        lock (_stateGate) return (_userId, _token, _t1);
    }

    public bool IsSignedIn
    {
        get
        {
            var (userId, token, _) = SnapshotState();
            return userId.Length > 0 && userId != "0" && token.Length > 0;
        }
    }

    public string UserId => SnapshotState().UserId;

    public string Token => SnapshotState().Token;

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

    

    public string StateJson()
    {
        var (userId, token, t1) = SnapshotState();
        return KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("userid", userId);
            writer.WriteString("token", token);
            writer.WriteString("t1", t1);
            writer.WriteString("guid", _guid);
            writer.WriteString("uuid", _uuid);
            writer.WriteString("mac", _mac);
            writer.WriteString("dev", _dev);
            writer.WriteString("dfid", _dfid);
            writer.WriteEndObject();
        });
    }

    public bool HasDfid => _dfid.Length > 0 && _dfid != "-";

    public async Task<bool> EnsureDeviceRegisteredAsync(CancellationToken ct)
    {
        if (HasDfid) return true;
        if (Environment.TickCount64 < _deviceRegisterRetryAt) return false;
        await _deviceGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (HasDfid) return true;
            if (Environment.TickCount64 < _deviceRegisterRetryAt) return false;
            // 优先当前 v3 注册机，失败回退 v2；签名优先 Android 盐，部分版本使用 1014 注册盐。
            (string Path, WireSign Sign)[] attempts =
            [
                ("/risk/v3/r_register_dev", WireSign.Default),
                ("/risk/v2/r_register_dev", WireSign.Default),
                ("/risk/v3/r_register_dev", WireSign.Register),
            ];
            foreach (var (path, sign) in attempts)
            {
                ct.ThrowIfCancellationRequested();
                if (await TryRegisterDeviceAsync(path, sign, ct).ConfigureAwait(false)) return true;
            }
            _deviceRegisterRetryAt = Environment.TickCount64 + 60_000;
            return false;
        }
        finally
        {
            _deviceGate.Release();
        }
    }

    private async Task<bool> TryRegisterDeviceAsync(string path, WireSign sign, CancellationToken ct)
    {
        var (userId, token, _) = SnapshotState();
        string deviceJson = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("availableRamSize", 4983533568L);
            writer.WriteNumber("availableRomSize", 48114719L);
            writer.WriteNumber("availableSDSize", 48114717L);
            writer.WriteString("basebandVer", "");
            writer.WriteNumber("batteryLevel", 100);
            writer.WriteNumber("batteryStatus", 3);
            writer.WriteString("brand", "Redmi");
            writer.WriteString("buildSerial", "unknown");
            writer.WriteString("device", "marble");
            writer.WriteString("imei", _guid);
            writer.WriteString("imsi", "");
            writer.WriteString("manufacturer", "Xiaomi");
            writer.WriteString("uuid", _uuid);
            foreach (string sensor in new[]
                     {
                         "accelerometer", "gravity", "gyroscope", "light", "magnetic",
                         "orientation", "pressure", "step_counter", "temperature",
                     })
            {
                writer.WriteBoolean(sensor, false);
                writer.WriteString(sensor + "Value", "");
            }
            writer.WriteEndObject();
        });

        try
        {
            var (cipher, aesKey) = KugouProtocol.PlaylistAesEncrypt(deviceJson);
            string p = KugouProtocol.RsaEncryptPkcs1(Encoding.UTF8.GetBytes(KugouJson.Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("aes", aesKey);
                writer.WriteString("uid", userId);
                writer.WriteString("token", token);
                writer.WriteEndObject();
            })));
            var request = new WireRequest
            {
                Method = "POST",
                Base = KugouClientProfile.DeviceRegisterHost,
                Path = path,
                Body = cipher,
                Sign = sign,
            };
            request.Params.Add(("part", "1"));
            request.Params.Add(("platid", "1"));
            request.Params.Add(("p", p));
            using var attemptTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attemptTimeout.CancelAfter(TimeSpan.FromSeconds(4));
            byte[] raw;
            try
            {
                raw = await SendRawAsync(request, attemptTimeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return false;
            }
            catch (BackendException)
            {
                return false;
            }
            using var response = KugouProtocol.PlaylistDecryptResponse(raw, aesKey);
            var root = response.RootElement;
            string dfid = "";
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("status", out var status) && status.TryGetInt32(out int statusValue) && statusValue == 1
                && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("dfid", out var dfidValue) && dfidValue.ValueKind == JsonValueKind.String)
                dfid = dfidValue.GetString() ?? "";
            if (dfid.Length == 0 || dfid == "-") return false;
            _dfid = dfid;
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
    }

    
    public async Task<JsonDocument> QrKeyAsync(CancellationToken ct)
    {
        var request = new WireRequest
        {
            Base = KugouClientProfile.WebHost,
            Path = "/v2/qrcode",
            Sign = WireSign.Web,
        };
        request.Params.Add(("appid", KugouClientProfile.QrBootstrapAppId));
        request.Params.Add(("clientver", KugouClientProfile.QrBootstrapClientVersion));
        request.Params.Add(("type", "1"));
        request.Params.Add(("plat", "4"));
        request.Params.Add(("srcappid", KugouClientProfile.QrBootstrapSrcAppId));
        request.Params.Add(("qrcode_txt", KugouClientProfile.QrText));

        JsonDocument response = await SendAsync(request, ct).ConfigureAwait(false);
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
            var (size, modules) = KugouProtocol.QrMatrix(KugouClientProfile.QrText + "qrcode=" + key);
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

    
    
    
    
    public async Task<JsonDocument> QrStatusAsync(string key, CancellationToken ct)
    {
        var request = new WireRequest
        {
            Base = KugouClientProfile.WebHost,
            Path = "/v2/get_userinfo_qrcode",
            Sign = WireSign.Web,
        };
        request.Params.Add(("plat", "4"));
        request.Params.Add(("appid", KugouClientProfile.AppId));
        request.Params.Add(("srcappid", KugouClientProfile.QrBootstrapSrcAppId));
        request.Params.Add(("qrcode", key));

        return await SendAsync(request, ct).ConfigureAwait(false);
    }

    public string StateJsonWith(string userId, string token)
    {
        return KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("userid", userId);
            writer.WriteString("token", token);
            writer.WriteString("t1", "");
            writer.WriteString("guid", _guid);
            writer.WriteString("uuid", _uuid);
            writer.WriteString("mac", _mac);
            writer.WriteString("dev", _dev);
            writer.WriteString("dfid", _dfid);
            writer.WriteEndObject();
        });
    }

    public async Task<JsonDocument> RefreshAsync(CancellationToken ct)
    {
        var (userId, token, oldT1) = SnapshotState();
        if (token.Length == 0 || userId == "0") throw new BackendException("no session");
        long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string t1 = KugouProtocol.T1(oldT1, ms);
        string t2 = KugouProtocol.T2(_guid, _mac, _dev, ms);
        string p3 = KugouProtocol.P3Encrypt(ms, token);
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
            writer.WriteString("dfid", _dfid);
            writer.WriteString("p3", p3);
            writer.WriteNumber("plat", 1);
            writer.WriteString("t1", t1);
            writer.WriteString("t2", t2);
            writer.WriteString("t3", KugouProtocol.T3);
            writer.WriteString("pk", pk);
            writer.WriteString("params", paramsEnc);
            writer.WriteString("userid", userId);
            writer.WriteNumber("clienttime_ms", ms);
            writer.WriteString("dev", _dev);
            writer.WriteEndObject();
        });

        var request = new WireRequest
        {
            Method = "POST",
            Base = KugouClientProfile.LoginHost,
            Path = "/v5/login_by_token",
            Router = KugouClientProfile.LoginRouter,
            Body = body,
        };
        JsonDocument response = await SendAsync(request, ct).ConfigureAwait(false);
        return FinishAuth(response, aesKey);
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
                string? newUserId = null;
                string? newToken = null;
                string? newT1 = null;
                if (finalData.TryGetProperty("userid", out var userId))
                {
                    string text = KugouProtocol.ValueText(userId);
                    if (text.Length > 0) newUserId = text;
                }
                if (finalData.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String)
                {
                    string text = token.GetString() ?? "";
                    if (text.Length > 0) newToken = text;
                }
                if (finalData.TryGetProperty("t1", out var t1)) newT1 = KugouProtocol.ValueText(t1);
                if (newUserId is not null || newToken is not null || newT1 is not null)
                {
                    lock (_stateGate)
                    {
                        if (newUserId is not null) _userId = newUserId;
                        if (newToken is not null) _token = newToken;
                        if (newT1 is not null) _t1 = newT1;
                    }
                }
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

    

    public async Task<JsonDocument> DailyAsync(CancellationToken ct)
    {
        var (userId, _, _) = SnapshotState();
        string body = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("platform", "android");
            writer.WriteString("userid", userId);
            writer.WriteEndObject();
        });
        return await SendAsync(new WireRequest
        {
            Method = "POST",
            Path = "/everyday_song_recommend",
            Router = KugouClientProfile.DailyRouter,
            Body = body,
        }, ct).ConfigureAwait(false);
    }

    public async Task<JsonDocument> DeletePlaylistAsync(string listId, CancellationToken ct)
    {
        var (userId, token, _) = SnapshotState();
        if (token.Length == 0 || userId == "0") throw new BackendException("no session");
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
            writer.WriteString("uid", userId);
            writer.WriteString("token", token);
            writer.WriteEndObject();
        });
        string p = KugouProtocol.RsaEncryptPkcs1(Encoding.UTF8.GetBytes(keyPayload)).ToUpperInvariant();
        string signKey = KugouProtocol.DefaultKey(clienttime);

        var request = new WireRequest
        {
            Method = "POST",
            Path = "/v2/delete_list",
            Router = KugouClientProfile.DeletePlaylistRouter,
            Body = aesStr,
        };
        request.Params.Add(("clienttime", clienttime));
        request.Params.Add(("key", signKey));
        request.Params.Add(("last_area", "gztx"));
        request.Params.Add(("clientver", KugouClientProfile.ClientVersion));
        request.Params.Add(("appid", KugouClientProfile.AppId));
        request.Params.Add(("last_time", clienttime));
        request.Params.Add(("p", p));
        byte[] raw = await SendRawAsync(request, ct).ConfigureAwait(false);
        return KugouProtocol.PlaylistDecryptResponse(raw, aesKey);
    }

    public Task<JsonDocument> RequestAsync(WireRequest request, CancellationToken ct) => SendAsync(request, ct);

    

    
    private static long _coverTempSeq;

    
    // 封面是可选资源：网络/服务失败以错误文本返回，不通过异常驱动流程
    public static async Task<string?> CoverAsync(string url, string path, CancellationToken ct)
    {
        if (!TryCreateHttpUri(url, out Uri? uri))
            return "http: invalid url";

        var (bytes, error) = await SendBytesWithRetryAsync(
            () => CreateImageRequest(uri!), MaxImageBodyBytes, retryTransient: true, ct).ConfigureAwait(false);
        if (error is not null) return error;
        if (bytes is null || bytes.Length == 0) return "cover: empty image";

        string temp = path + "." + Interlocked.Increment(ref _coverTempSeq).ToString(CultureInfo.InvariantCulture) + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDelete(temp);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            return $"png write: {ex.Message}";
        }
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            return $"png rename: {ex.Message}";
        }
        return null;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private const int MaxHttpRetries = 2;

    private static bool TryCreateHttpUri(string url, out Uri? uri)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return true;
        uri = null;
        return false;
    }

    private static bool IsTransientStatus(int code)
        => code is 408 or 425 or 429 || code >= 500;

    private static bool IsTransientException(Exception ex)
        => ex is HttpRequestException or IOException or SocketException;

    private static Task RetryDelayAsync(int retry, CancellationToken ct)
        => Task.Delay(TimeSpan.FromMilliseconds(200 * retry), ct);

    private static HttpRequestMessage CreateImageRequest(Uri uri)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, uri);
        message.Headers.TryAddWithoutValidation("User-Agent", KugouClientProfile.UserAgent);
        return message;
    }

    // 所有 HTTP 请求共用的重试与异常归类入口：瞬时错误最多重试 MaxHttpRetries 次，
    // 返回错误文本而不是抛出预期异常，调用方决定抛出 BackendException 还是降级处理。
    private static async Task<(byte[]? Bytes, string? Error)> SendBytesWithRetryAsync(
        Func<HttpRequestMessage> requestFactory, long maxBytes, bool retryTransient, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var message = requestFactory();
                using var response = await SharedHttp.Value.SendAsync(
                    message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                int code = (int)response.StatusCode;
                if (code >= 400)
                {
                    if (retryTransient && IsTransientStatus(code) && attempt < MaxHttpRetries)
                    {
                        await RetryDelayAsync(attempt + 1, ct).ConfigureAwait(false);
                        continue;
                    }
                    return (null, $"http: status code {code}");
                }
                return (await ReadBodyAsync(response, maxBytes, ct).ConfigureAwait(false), null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (BackendException ex)
            {
                return (null, ex.Message);
            }
            catch (OperationCanceledException)
            {
                return (null, "请求超时");
            }
            catch (Exception ex) when (retryTransient && IsTransientException(ex) && attempt < MaxHttpRetries)
            {
                await RetryDelayAsync(attempt + 1, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsHttpError(ex))
            {
                return (null, $"http: {ex.Message}");
            }
        }
    }

    private async Task<JsonDocument> SendAsync(WireRequest request, CancellationToken ct)
    {
        byte[] bytes = await SendRawAsync(request, ct).ConfigureAwait(false);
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

    private async Task<byte[]> SendRawAsync(WireRequest request, CancellationToken ct)
    {
        if (IsRetired()) throw new BackendException("session closed");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        var token = linked.Token;
        try
        {
            await _requestSlots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (IsRetired()) throw new BackendException("session closed");
                return await SendRawCoreAsync(request, token).ConfigureAwait(false);
            }
            finally
            {
                _requestSlots.Release();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new BackendException("session closed");
        }
    }

    private async Task<byte[]> SendRawCoreAsync(WireRequest request, CancellationToken ct)
    {
        if (IsRetired()) throw new BackendException("session closed");
        var (userId, token, _) = SnapshotState();
        string clienttime = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000).ToString(CultureInfo.InvariantCulture);
        string dfid = _dfid;
        // Stable device identity for the whole session: mid derives from guid,
        // uuid is persisted (defaults to guid), dfid comes from device registration.
        string mid = Mid;
        string uuid = _uuid;

        var parameters = new List<(string Key, string Value)>(request.Params.Count + 8);
        parameters.AddRange(request.Params);
        if (!request.ClearDefaults)
        {
            PushDefault(parameters, "appid", KugouClientProfile.AppId);
            PushDefault(parameters, "clientver", KugouClientProfile.ClientVersion);
            PushDefault(parameters, "dfid", dfid);
            PushDefault(parameters, "mid", mid);
            PushDefault(parameters, "uuid", uuid);
            PushDefault(parameters, "userid", userId);
            PushDefault(parameters, "clienttime", clienttime);
            if (token.Length > 0) PushDefault(parameters, "token", token);
        }

        if (request.Sign == WireSign.V5)
        {
            string? hash = Find(parameters, "hash");
            if (hash is not null)
            {
                string userid = Find(parameters, "userid") ?? "";
                string paramMid = Find(parameters, "mid") ?? mid;
                string appId = Find(parameters, "appid") ?? KugouClientProfile.AppId;
                string key = KugouProtocol.V5Key(hash, appId, paramMid, userid);
                parameters.RemoveAll(static p => p.Key == "key");
                parameters.Add(("key", key));
            }
        }

        string body = request.Method == "POST" ? request.Body ?? "" : "";
        string signature = request.Sign switch
        {
            WireSign.None => "",
            WireSign.Web => KugouProtocol.Sign(KugouClientProfile.WebSalt, parameters, ""),
            WireSign.Register => KugouProtocol.SignRegister(parameters),
            _ => KugouProtocol.Sign(KugouClientProfile.LiteSalt, parameters, body),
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
        string? paramTime = Find(parameters, "clienttime");
        byte[]? postBody = request.Method == "POST" ? Encoding.UTF8.GetBytes(body) : null;

        HttpRequestMessage CreateMessage()
        {
            var message = new HttpRequestMessage(new HttpMethod(request.Method), url);
            if (!string.IsNullOrEmpty(request.Router))
                message.Headers.TryAddWithoutValidation("x-router", request.Router);
            message.Headers.TryAddWithoutValidation("User-Agent", KugouClientProfile.UserAgent);
            message.Headers.TryAddWithoutValidation("KG-USER-AGENT", KugouClientProfile.KgUserAgent);
            message.Headers.TryAddWithoutValidation("dfid", dfid);
            message.Headers.TryAddWithoutValidation("mid", mid);
            message.Headers.TryAddWithoutValidation("uuid", uuid);
            if (paramTime is not null) message.Headers.TryAddWithoutValidation("clienttime", paramTime);
            message.Headers.TryAddWithoutValidation("kg-rc", "1");
            message.Headers.TryAddWithoutValidation("kg-thash", "5d816a0");
            message.Headers.TryAddWithoutValidation("kg-rec", "1");
            message.Headers.TryAddWithoutValidation("kg-rf", "B9EDA08A64250DEFFBCADDEE00F8F25F");
            if (token.Length > 0)
            {
                string cookie = "userid=" + userId + "; token=" + token;
                if (HasDfid) cookie += "; dfid=" + dfid;
                message.Headers.TryAddWithoutValidation("Cookie", cookie);
            }
            foreach (var (key, value) in request.Headers) message.Headers.TryAddWithoutValidation(key, value);
            if (postBody is not null) message.Content = new ByteArrayContent(postBody);
            return message;
        }

        // 只对无副作用的 GET 请求自动重试瞬时失败
        var (bytes, error) = await SendBytesWithRetryAsync(
            CreateMessage, MaxApiBodyBytes, retryTransient: request.Method == "GET", ct).ConfigureAwait(false);
        if (error is not null) throw new BackendException(error);
        return bytes!;
    }

    private const long MaxApiBodyBytes = 16 * 1024 * 1024;
    private const long MaxImageBodyBytes = 16 * 1024 * 1024;

    private static bool IsHttpError(Exception ex)
        => ex is HttpRequestException or IOException or SocketException or OperationCanceledException
            or InvalidOperationException or UriFormatException;

    private static async Task<byte[]> ReadBodyAsync(HttpResponseMessage response, long maxBytes, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is long declared && declared > maxBytes)
            throw new BackendException($"response too large ({declared} bytes)");
        using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        byte[] chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maxBytes) throw new BackendException($"response too large (> {maxBytes} bytes)");
                buffer.Write(chunk, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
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

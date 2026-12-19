using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg.Backend;
using SpicaKg.Backend.Kugou;

internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string name)
    {
        if (ok)
        {
            Console.WriteLine("ok   " + name);
        }
        else
        {
            Console.WriteLine("FAIL " + name);
            _failures++;
        }
    }

    private static void Equal<T>(T actual, T expected, string name)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected))
        {
            Console.WriteLine("ok   " + name);
        }
        else
        {
            Console.WriteLine($"FAIL {name}\n  actual:   {actual}\n  expected: {expected}");
            _failures++;
        }
    }

    private static async Task<int> Main()
    {
        Md5Vectors();
        Signature();
        Mid();
        Aes();
        Rsa();
        PercentEncoding();
        Qr();
        Jpeg();
        Png();
        CoverFormats();
        CanonicalJson();
        PlaylistCrypto();
        FinishAuthMerge();
        await HttpWire();
        await CoverRetry();
        CheckInSpecs();
        PlayUrlSpecs();
        Lyrics();
        return _failures == 0 ? 0 : 1;
    }

    private static void Md5Vectors()
    {
        Equal(KugouProtocol.Md5Str(""), "", "md5 empty");
        Equal(KugouProtocol.Md5Str("abc"), "900150983cd24fb0d6963f7d28e17f72", "md5 abc");
        Equal(KugouProtocol.Md5Str("你好"), "7eca689f0d3389d9dea66ae112e5cfd7", "md5 utf8");
    }

    private static void Signature()
    {
        var parameters = new List<(string, string)> { ("b", "2"), ("a", "1") };
        string expected = KugouProtocol.Md5Str(
            KugouProtocol.LiteSalt + "a=1b=2{\"x\":1}" + KugouProtocol.LiteSalt);
        Equal(KugouProtocol.Sign(KugouProtocol.LiteSalt, parameters, "{\"x\":1}"), expected, "sign with body");
        string empty = KugouProtocol.Md5Str(KugouProtocol.LiteSalt + "a=1b=2" + KugouProtocol.LiteSalt);
        Equal(KugouProtocol.Sign(KugouProtocol.LiteSalt, parameters, ""), empty, "sign no body");
    }

    private static void Mid()
    {
        Equal(KugouProtocol.CalcMid("-"), "68358509610070717889884130747296293671", "mid decimal of md5");
    }

    private static void Aes()
    {
        string hex = KugouProtocol.AesEncrypt("hello", KugouProtocol.T1Key, KugouProtocol.T1Iv);
        Equal(hex, "c6f724042d128e154786f36ffe3eea6c", "aes fixed vector");
        Equal(KugouProtocol.AesDecrypt(hex, KugouProtocol.T1Key, KugouProtocol.T1Iv), "hello", "aes round trip");
        var (cipher, key) = KugouProtocol.AesEncryptRandom("{\"a\":1}");
        Equal(key.Length, 16, "random key length");
        Equal(KugouProtocol.TryAesDecryptRandom(cipher, key), "{\"a\":1}", "aes random round trip");
        Equal(KugouProtocol.TryAesDecryptRandom("zz", key), null, "aes bad hex returns null");
    }

    private static readonly string RsaVector =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rsa_vector.txt")).Trim();

    private static void Rsa()
    {
        string output = KugouProtocol.RsaEncryptRaw(
            Encoding.UTF8.GetBytes("{\"clienttime_ms\":1700000000000,\"key\":\"abcdefghijklmnop\"}"));
        Equal(output.Length, 256, "rsa raw length");
        Equal(output, RsaVector, "rsa raw vector");
        string pkcs1 = KugouProtocol.RsaEncryptPkcs1(Encoding.UTF8.GetBytes("{\"a\":1}"));
        Equal(pkcs1.Length, 256, "rsa pkcs1 length");
        bool tooLong = false;
        try { KugouProtocol.RsaEncryptPkcs1(new byte[200]); } catch (BackendException) { tooLong = true; }
        Check(tooLong, "rsa pkcs1 too long");
    }

    private static void PercentEncoding()
    {
        Equal(KugouProtocol.PercentEncode("a-b.c_d~e"), "a-b.c_d~e", "percent unreserved");
        Equal(KugouProtocol.PercentEncode("a b&c=d"), "a%20b%26c%3Dd", "percent reserved");
        Equal(KugouProtocol.PercentEncode("中"), "%E4%B8%AD", "percent utf8");
    }

    private static void Qr()
    {
        string url = KugouProtocol.QrText + "qrcode=dfb0a56fc0ed3a4d39a552a8feeb87621001";
        var (size, modules) = KugouProtocol.QrMatrix(url);
        Equal(modules.Length, size * size, "qr module count");
        Check(size >= 41 && size <= 177, $"qr size sane ({size})");
        int at(int row, int col) => modules[row * size + col];
        Check(at(0, 0) == '1' && at(0, size - 1) == '1' && at(size - 1, 0) == '1', "qr finder corners dark");
        Check(at(1, 1) == '0' && at(1, size - 2) == '0' && at(size - 2, 1) == '0', "qr finder inner light");
    }

    private static readonly string JpegVector =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "jpeg_vector.txt")).Trim();

    private static void Jpeg()
    {
        byte[] bytes = Convert.FromBase64String(JpegVector);
        Check(KugouProtocol.IsSupportedCover(bytes), "jpeg cover accepted");
        Check(!KugouProtocol.IsSupportedCover(Encoding.ASCII.GetBytes("not an image")), "unknown cover rejected");
    }

    private static void Png()
    {
        byte[] rgba = [1, 2, 3, 255, 4, 5, 6, 255, 7, 8, 9, 255, 10, 11, 12, 255];
        byte[] png = KugouProtocol.EncodePng(2, 2, rgba);
        Check(KugouProtocol.IsPlainRgbaPng(png), "png plain rgba");
        Equal(BitConverter.ToString(png[..8]), "89-50-4E-47-0D-0A-1A-0A", "png signature");
        Equal(Encoding.ASCII.GetString(png, 12, 4), "IHDR", "png IHDR");
        Equal((png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19], 2, "png width");
        Equal((png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23], 2, "png height");
        Equal(BitConverter.ToString(png[24..29]), "08-06-00-00-00", "png ihdr flags");
        Equal(Encoding.ASCII.GetString(png, png.Length - 8, 4), "IEND", "png IEND");

        
        int at = 8;
        byte[]? filtered = null;
        while (at + 8 <= png.Length)
        {
            int length = (png[at] << 24) | (png[at + 1] << 16) | (png[at + 2] << 8) | png[at + 3];
            string kind = Encoding.ASCII.GetString(png, at + 4, 4);
            if (kind == "IDAT") filtered = png[(at + 8)..(at + 8 + length)];
            at += 12 + length;
        }
        using var input = new MemoryStream(filtered!);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        byte[] raw = output.ToArray();
        Equal(raw.Length, (2 * 4 + 1) * 2, "png filtered length");
        Check(raw[0] == 4 && raw[9] == 4, "png paeth filter bytes");

        
        bool roundTrip = true;
        int stride = 8;
        byte[] restored = new byte[4 * 4];
        for (int y = 0; y < 2; y++)
        {
            int baseIndex = y * (stride + 1);
            if (raw[baseIndex] != 4) roundTrip = false;
            for (int x = 0; x < stride; x++)
            {
                byte left = x >= 4 ? restored[y * stride + x - 4] : (byte)0;
                byte up = y > 0 ? restored[(y - 1) * stride + x] : (byte)0;
                byte upLeft = x >= 4 && y > 0 ? restored[(y - 1) * stride + x - 4] : (byte)0;
                int p = left + up - upLeft;
                int pa = Math.Abs(p - left), pb = Math.Abs(p - up), pc = Math.Abs(p - upLeft);
                byte predictor = pa <= pb && pa <= pc ? left : pb <= pc ? up : upLeft;
                restored[y * stride + x] = (byte)(raw[baseIndex + 1 + x] + predictor);
            }
        }
        for (int i = 0; i < rgba.Length; i++) if (restored[i] != rgba[i]) roundTrip = false;
        Check(roundTrip, "png pixels round trip");
    }

    private static void CoverFormats()
    {
        byte[] rgbPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAE0lEQVR4nGP4z8DAAMIM/7lE5AAaWAM6VmOiPAAAAABJRU5ErkJggg==");
        Check(KugouProtocol.IsPng(rgbPng), "rgb png recognized");
        Check(KugouProtocol.IsSupportedCover(rgbPng), "rgb png cover accepted");
        Check(!KugouProtocol.IsPlainRgbaPng(rgbPng), "rgb png is not plain rgba");
        Check(KugouProtocol.IsSupportedCover(Convert.FromBase64String(JpegVector)), "jpeg cover accepted via cover check");
        Check(!KugouProtocol.IsSupportedCover(Encoding.ASCII.GetBytes("not an image")), "unknown cover rejected");
    }

    private static void CanonicalJson()
    {
        string json = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("b", "中文");
            writer.WriteNumber("a", 1);
            writer.WriteStartObject("nested");
            writer.WriteNumber("z", 2);
            writer.WriteNumber("m", 3);
            writer.WriteEndObject();
            writer.WriteEndObject();
        });
        Equal(json, "{\"a\":1,\"b\":\"中文\",\"nested\":{\"m\":3,\"z\":2}}", "canonical json sorted raw utf8");

        string fromSpec = KugouJson.Canonical(JsonDocument.Parse("{\"z\":[3,{\"b\":1,\"a\":2}],\"a\":null}").RootElement);
        Equal(fromSpec, "{\"a\":null,\"z\":[3,{\"a\":2,\"b\":1}]}", "canonical nested array");
    }

    private static void PlaylistCrypto()
    {
        string json = "{\"listid\":123,\"total_ver\":0,\"type\":1}";
        var (cipher, key) = KugouProtocol.PlaylistAesEncrypt(json);
        Equal(key.Length, 6, "playlist key length");
        Check(KugouProtocol.TryPlaylistAesDecrypt(Convert.FromBase64String(cipher), key, out string plain), "playlist decrypt ok");
        Equal(plain, json, "playlist decrypt value");
        Check(!KugouProtocol.TryPlaylistAesDecrypt(Convert.FromBase64String(cipher), "wrong1", out _), "playlist decrypt wrong key");
        
        string wrapped = "{\"status\":1,\"data\":\"" + cipher + "\"}";
        using JsonDocument doc = KugouProtocol.PlaylistDecryptResponse(Encoding.UTF8.GetBytes(wrapped), key);
        Equal(doc.RootElement.GetProperty("listid").GetInt64(), 123, "playlist wrapped response");
        
        bool failed = false;
        try { KugouProtocol.PlaylistDecryptResponse(Encoding.UTF8.GetBytes("oops"), key); }
        catch (BackendException ex) { failed = ex.Message.StartsWith("non-json response: ", StringComparison.Ordinal); }
        Check(failed, "playlist non-json rejected");
    }

    private static void FinishAuthMerge()
    {
        using var session = new KugouWireSession("{}");
        var (cipher, tempKey) = KugouProtocol.AesEncryptRandom(
            "{\"token\":\"newtok\",\"userid\":12345,\"t1\":\"newt1\",\"nickname\":\"昵称\"}");
        string responseJson =
            "{\"status\":1,\"data\":{\"extra\":\"keep\",\"token\":\"old\",\"secu_params\":\"" + cipher + "\"}}";
        using (JsonDocument response = JsonDocument.Parse(responseJson))
        {
            using JsonDocument merged = session.FinishAuth(response, tempKey);
            var data = merged.RootElement.GetProperty("data");
            Equal(data.GetProperty("extra").GetString(), "keep", "finish_auth keeps original data");
            Equal(data.GetProperty("token").GetString(), "newtok", "finish_auth overrides token");
            Equal(data.GetProperty("userid").GetInt32(), 12345, "finish_auth merges number value");
            Equal(data.GetProperty("nickname").GetString(), "昵称", "finish_auth merges extra utf8");
            Equal(data.GetProperty("t1").GetString(), "newt1", "finish_auth merges t1");
            Equal(merged.RootElement.GetProperty("status").GetInt32(), 1, "finish_auth keeps status");
        }
        using (JsonDocument state = JsonDocument.Parse(session.StateJson()))
        {
            var root = state.RootElement;
            Equal(root.GetProperty("userid").GetString(), "12345", "finish_auth updates session userid");
            Equal(root.GetProperty("token").GetString(), "newtok", "finish_auth updates session token");
            Equal(root.GetProperty("t1").GetString(), "newt1", "finish_auth updates session t1");
        }

        
        using var fresh = new KugouWireSession("{}");
        using (JsonDocument bad = JsonDocument.Parse("{\"status\":1,\"data\":{\"secu_params\":\"zz\"}}"))
        {
            using JsonDocument unchanged = fresh.FinishAuth(bad, tempKey);
            Equal(unchanged.RootElement.GetProperty("data").GetProperty("secu_params").GetString(), "zz",
                "finish_auth bad secu unchanged");
        }
        using (JsonDocument state = JsonDocument.Parse(fresh.StateJson()))
            Equal(state.RootElement.GetProperty("userid").GetString(), "0", "finish_auth bad secu keeps guest");

        using (JsonDocument failed = JsonDocument.Parse("{\"status\":2,\"data\":{\"secu_params\":\"" + cipher + "\"}}"))
        {
            using JsonDocument unchanged = fresh.FinishAuth(failed, tempKey);
            Equal(unchanged.RootElement.GetProperty("status").GetInt32(), 2, "finish_auth non-success unchanged");
        }
    }

    private static void CheckInSpecs()
    {
        var claim = KugouMusicBackend.DailyVipClaimSpec("2026-12-17");
        Check(claim.Method == "POST" && claim.Path == "/youth/v1/recharge/receive_vip_listen_song",
            "daily vip claim endpoint");
        Check(claim.Params.Contains(("source_id", "90139"))
            && claim.Params.Contains(("receive_day", "2026-12-17")), "daily vip claim params");

        var upgrade = KugouMusicBackend.DailyVipUpgradeSpec("42");
        Check(upgrade.Method == "POST" && upgrade.Path == "/youth/v1/listen_song/upgrade_vip_reward",
            "daily vip upgrade endpoint");
        Check(upgrade.Params.Contains(("kugouid", "42")) && upgrade.Params.Contains(("ad_type", "1")),
            "daily vip upgrade params");

        using var claimedDoc = JsonDocument.Parse("{\"status\":1,\"error_code\":0}");
        var claimed = KugouMusicBackend.ParseClaimResult(claimedDoc.RootElement);
        Check(claimed.New && !claimed.Already && claimed.Message.Length > 0, "claim status 1 parsed as claimed");

        using var duplicateDoc = JsonDocument.Parse("{\"status\":0,\"error_code\":131001}");
        var duplicate = KugouMusicBackend.ParseClaimResult(duplicateDoc.RootElement);
        Check(!duplicate.New && duplicate.Already, "claim 131001 parsed as already claimed");

        using var upgradeDoc = JsonDocument.Parse("{\"status\":1,\"error_code\":0,\"data\":{\"recharge_hours\":24}}");
        var upgraded = KugouMusicBackend.ParseUpgradeResult(upgradeDoc.RootElement);
        Check(upgraded.New && !upgraded.Already && upgraded.Hours == 24, "upgrade status 1 parsed with hours");

        using var upgradeDuplicateDoc = JsonDocument.Parse("{\"status\":0,\"error_code\":297002,\"error_msg\":\"已经领取过升级vip奖励\"}");
        var upgradeDuplicate = KugouMusicBackend.ParseUpgradeResult(upgradeDuplicateDoc.RootElement);
        Check(!upgradeDuplicate.New && upgradeDuplicate.Already, "upgrade 297002 parsed as already claimed");
    }

    private static void PlayUrlSpecs()
    {
        var song = new Song("998877", "Song", "Artist", "Album", 200, "", "FLAC", "", "", 0, false,
            "ABCDEF", "12345", "998877", "");
        var spec = KugouMusicBackend.PlayUrlSpec(song, "flac");
        Equal(spec.Method, "GET", "play url method");
        Equal(spec.Path, "/v5/url", "play url path");
        Equal(spec.Router, "trackercdn.kugou.com", "play url router");
        Check(spec.Params.Contains(("hash", "abcdef")), "play url lowercase hash");
        Check(spec.Params.Contains(("album_id", "12345")), "play url album id");
        Check(spec.Params.Contains(("album_audio_id", "998877")), "play url album audio id");
        Check(spec.Params.Contains(("kcard", "0")), "play url kcard param");
        Check(spec.Params.Contains(("quality", "flac")), "play url quality param");

        var idFallback = KugouMusicBackend.PlayUrlSpec(song with { MixSongId = "" }, "128");
        Check(idFallback.Params.Contains(("album_audio_id", "998877")), "play url album audio id falls back to song id");
        var invalidIds = KugouMusicBackend.PlayUrlSpec(song with { AlbumId = "x", MixSongId = "y" }, "128");
        Check(invalidIds.Params.Contains(("album_id", "0"))
            && invalidIds.Params.Contains(("album_audio_id", "0")), "play url invalid ids become 0");

        using (var doc = JsonDocument.Parse(
            "{\"status\":1,\"error_code\":0,\"url\":[\"https://fs.kugou.com/a.mp3\",\"https://b.mp3\"]}"))
        {
            var info = KugouMusicBackend.ParsePlayUrlResponse(doc.RootElement);
            Check(info.HasUrl && info.Url == "https://fs.kugou.com/a.mp3" && info.Status == 1,
                "play url response parses url array");
        }
        using (var doc = JsonDocument.Parse(
            "{\"status\":1,\"backup_url\":\"https://backup.kugou.com/b.mp3\"}"))
        {
            var info = KugouMusicBackend.ParsePlayUrlResponse(doc.RootElement);
            Check(info.HasUrl && info.Url == "https://backup.kugou.com/b.mp3", "play url response uses backup_url");
        }
        using (var doc = JsonDocument.Parse(
            "{\"status\":0,\"error_code\":20028,\"message\":\"本次请求需要验证\",\"url\":[]}"))
        {
            var info = KugouMusicBackend.ParsePlayUrlResponse(doc.RootElement);
            Check(!info.HasUrl && info.ErrorCode == 20028 && info.Message.Contains("验证"),
                "play url response parses failure details");
        }
        using (var doc = JsonDocument.Parse(
            "{\"status\":1,\"url\":[\"not-a-url\"]}"))
        {
            var info = KugouMusicBackend.ParsePlayUrlResponse(doc.RootElement);
            Check(!info.HasUrl, "play url response rejects non-http url");
        }

        var verify = KugouMusicBackend.UserVerifySpec();
        Check(verify.Base == KugouProtocol.Gateway && verify.Path == "/v1/user_verify"
            && verify.Router == "trackercdngz.kugou.com" && verify.Params.Contains(("module_id", "51")),
            "auth user verify spec");
        var authorization = KugouMusicBackend.TrackAuthorizationSpec("abcd", "998877", "ua");
        Check(authorization.Path == "/v1/authorization"
            && authorization.Router == "trackercdngz.kugou.com"
            && authorization.Params.Contains(("authorization", "ua"))
            && authorization.Params.Contains(("album_audio_id", "998877"))
            && authorization.Params.Contains(("clientver", "11561"))
            && authorization.Params.Contains(("hash", "abcd")), "auth track authorization spec");
        var authUrl = KugouMusicBackend.AuthPlayUrlSpec("abcd", "flac", "12345", "998877", "auth", "123", "key");
        Check(authUrl.Path == "/tracker/v5/url" && authUrl.Sign == WireSign.None
            && authUrl.Params.Contains(("album_id", "12345"))
            && authUrl.Params.Contains(("album_audio_id", "998877"))
            && authUrl.Params.Contains(("auth", "auth"))
            && authUrl.Params.Contains(("open_time", "123"))
            && authUrl.Params.Contains(("need_ogg", "1"))
            && authUrl.Params.Contains(("module_id", "51"))
            && authUrl.Params.Contains(("key", "key")), "auth play url spec");

        var regInput = new List<(string Key, string Value)> { ("b", "2"), ("a", "1") };
        Equal(KugouProtocol.SignRegister(regInput), KugouProtocol.Md5Str("1014121014"), "register signature");
        using (var session = new KugouWireSession("{\"dfid\":\"dfid123\"}"))
        {
            Check(session.HasDfid, "wire session restores dfid");
            using var state = JsonDocument.Parse(session.StateJson());
            Equal(state.RootElement.GetProperty("dfid").GetString(), "dfid123", "wire state keeps dfid");
        }
    }

    private static void Lyrics()
    {
        string language = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            "{\"content\":[{\"type\":0,\"lyricContent\":[[\"he llo\"],[\"mi d\"],[\"wor ld\"]]},"
            + "{\"type\":1,\"lyricContent\":[[\"\"],[\"世\",\"界\"],[\"中间\"]]}],\"version\":1}"));
        string krc = "[id:$00000000]\n"
            + "[language:" + language + "]\n"
            + "[1000,1000]<0,500,0>Hello\n"
            + "[3000,1000]<0,500,0>World\n"
            + "[2000,1000]<0,500,0>Mid\n";
        var lines = KugouMusicBackend.ParseKrc(krc);
        Equal(lines.Length, 3, "krc line count");
        Equal(lines[0].Text, "Hello", "krc first line");
        Check(lines[0].Translation is null, "krc empty translation stays null");
        Equal(lines[1].Text, "Mid", "krc lines sorted by time");
        Equal(lines[1].Translation, "中间", "krc translation follows source line");
        Equal(lines[2].Translation, "世界", "krc last line translation");
        Check(lines[0].Words is { Length: 1 }, "krc word timing preserved");

        var lrc = KugouMusicBackend.ParseLrc(
            "[ti:Test]\n[00:01.00]Hello\n[00:01.00]你好\n[00:02.50]World\n[00:02.50]世界\n[00:02.50]重复\n");
        Equal(lrc.Length, 2, "lrc line count");
        Equal(lrc[0].Text, "Hello", "lrc first line");
        Equal(lrc[0].Translation, "你好", "lrc translation attached");
        Equal(lrc[1].Translation, "世界", "lrc second line translation");

        var broken = KugouMusicBackend.ParseKrc("[language:not-base64]\n[1000,1000]<0,500,0>Hello\n");
        Equal(broken.Length, 1, "krc bad language keeps lyrics");
        Check(broken[0].Translation is null, "krc bad language ignored");
    }

    
    private static async Task HttpWire()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string? received = null;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var buffer = new byte[8192];
            var accumulated = new StringBuilder();
            int headerEnd = -1;
            while (headerEnd < 0)
            {
                int n = await stream.ReadAsync(buffer);
                if (n <= 0) break;
                accumulated.Append(Encoding.UTF8.GetString(buffer, 0, n));
                headerEnd = accumulated.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal);
            }
            string head = accumulated.ToString()[..headerEnd];
            int contentLength = 0;
            foreach (string line in head.Split("\r\n"))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    contentLength = int.Parse(line[15..].Trim());
            }
            int bodyStart = headerEnd + 4;
            while (accumulated.Length - bodyStart < contentLength)
            {
                int n = await stream.ReadAsync(buffer);
                if (n <= 0) break;
                accumulated.Append(Encoding.UTF8.GetString(buffer, 0, n));
            }
            received = accumulated.ToString();
            byte[] response = Encoding.UTF8.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 12\r\nConnection: close\r\n\r\n{\"status\":1}");
            await stream.WriteAsync(response);
        });

        using (var session = new KugouWireSession("{\"userid\":\"42\",\"token\":\"tok\",\"guid\":\"g\",\"mac\":\"m\",\"dev\":\"d\"}"))
        {
            var request = new WireRequest
            {
                Method = "POST",
                Base = $"http://127.0.0.1:{port}",
                Path = "/v7/get_all_list",
                Router = "cloudlist.service.kugou.com",
            };
            request.Params.Add(("plat", "1"));
            request.Headers.Add(("kg-tid", "36"));
            request.Body = KugouJson.Build(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("userid", "42");
                writer.WriteString("token", "tok");
                writer.WriteNumber("page", 1);
                writer.WriteEndObject();
            });
            using var doc = await session.RequestAsync(request, CancellationToken.None);
            Equal(doc.RootElement.GetProperty("status").GetInt32(), 1, "wire response parsed");
        }
        await server;
        listener.Stop();

        string text = received ?? "";
        int lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
        string requestLine = text[..lineEnd];
        Check(requestLine.StartsWith("POST /v7/get_all_list?", StringComparison.Ordinal), "wire request line");
        Check(requestLine.Contains("plat=1", StringComparison.Ordinal), "wire query param");
        Check(requestLine.Contains("appid=3116", StringComparison.Ordinal), "wire default appid");
        Check(requestLine.Contains("clientver=11440", StringComparison.Ordinal), "wire default clientver");
        Check(requestLine.Contains("userid=42", StringComparison.Ordinal), "wire userid param");
        Check(requestLine.Contains("token=tok", StringComparison.Ordinal), "wire token param");
        Check(requestLine.Contains("signature=", StringComparison.Ordinal), "wire signature appended");
        Check(text.Contains("x-router: cloudlist.service.kugou.com", StringComparison.OrdinalIgnoreCase), "wire router header");
        Check(text.Contains("User-Agent: Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi", StringComparison.Ordinal), "wire user-agent header");
        Check(text.Contains("Cookie: userid=42; token=tok", StringComparison.Ordinal), "wire cookie header");
        Check(text.Contains("kg-tid: 36", StringComparison.Ordinal), "wire custom header");
        Check(text.Contains("\r\n\r\n{\"page\":1,\"token\":\"tok\",\"userid\":\"42\"}", StringComparison.Ordinal), "wire canonical body");

        
        using var broken = new KugouWireSession("{}");
        bool httpFailed = false;
        try
        {
            await broken.RequestAsync(new WireRequest { Base = "http://127.0.0.1:1", Path = "/x" }, CancellationToken.None);
        }
        catch (BackendException ex)
        {
            httpFailed = ex.Message.StartsWith("http: ", StringComparison.Ordinal);
        }
        Check(httpFailed, "wire http error becomes BackendException");

        bool reuseFailed = false;
        try
        {
            await broken.RequestAsync(new WireRequest { Base = "http://127.0.0.1:1", Path = "/x" }, CancellationToken.None);
        }
        catch (BackendException ex)
        {
            reuseFailed = ex.Message.StartsWith("http: ", StringComparison.Ordinal);
        }
        Check(reuseFailed, "wire session reusable after failure");

        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            bool canceled = false;
            try
            {
                await broken.RequestAsync(new WireRequest { Base = "http://127.0.0.1:1", Path = "/x" }, cts.Token);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            Check(canceled, "wire request honors cancellation");
        }

        var closed = new KugouWireSession("{}");
        closed.Dispose();
        bool closedError = false;
        try
        {
            await closed.RequestAsync(new WireRequest { Base = "http://127.0.0.1:1", Path = "/x" }, CancellationToken.None);
        }
        catch (BackendException ex)
        {
            closedError = ex.Message == "session closed";
        }
        Check(closedError, "wire session rejects requests after dispose");

        var slowListener = new TcpListener(IPAddress.Loopback, 0);
        slowListener.Start();
        int slowPort = ((IPEndPoint)slowListener.LocalEndpoint).Port;
        var serverReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseServer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowServer = Task.Run(async () =>
        {
            using var client = await slowListener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var buffer = new byte[4096];
            _ = await stream.ReadAsync(buffer);
            serverReceived.TrySetResult();
            await releaseServer.Task;
            try
            {
                byte[] response = Encoding.UTF8.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 12\r\nConnection: close\r\n\r\n{\"status\":1}");
                await stream.WriteAsync(response);
            }
            catch
            {
            }
        });
        var active = new KugouWireSession("{}");
        var slowRequest = active.RequestAsync(
            new WireRequest { Base = $"http://127.0.0.1:{slowPort}", Path = "/slow" }, CancellationToken.None);
        await serverReceived.Task.WaitAsync(TimeSpan.FromSeconds(2));
        active.Dispose();
        bool disposeCanceled = false;
        try
        {
            await slowRequest.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (BackendException ex)
        {
            disposeCanceled = ex.Message == "session closed";
        }
        catch (TimeoutException)
        {
        }
        releaseServer.TrySetResult();
        await slowServer;
        slowListener.Stop();
        Check(disposeCanceled, "wire dispose cancels in-flight request");
    }

    private static async Task CoverRetry()
    {
        string dir = Path.Combine(Path.GetTempPath(), "spica-wire-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int requests = 0;
            var server = Task.Run(async () =>
            {
                for (int i = 0; i < 3; i++)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    Interlocked.Increment(ref requests);
                    using var stream = client.GetStream();
                    var buffer = new byte[4096];
                    _ = await stream.ReadAsync(buffer);
                    (int code, string reason, byte[] body) = i < 2
                        ? (500, "Internal Server Error", Encoding.ASCII.GetBytes("err"))
                        : (200, "OK", Encoding.ASCII.GetBytes("img"));
                    string head = $"HTTP/1.1 {code} {reason}\r\nContent-Type: image/jpeg\r\n" +
                                  $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                    await stream.WriteAsync(body);
                }
            });
            string path = Path.Combine(dir, "cover.png");
            string? error = await KugouWireSession.CoverAsync(
                $"http://127.0.0.1:{port}/cover.jpg", path, CancellationToken.None);
            await server;
            listener.Stop();
            Equal(error, null, "cover retry succeeds after two 500");
            Equal(requests, 3, "cover retry uses two retries");
            Check(File.Exists(path) && Encoding.ASCII.GetString(File.ReadAllBytes(path)) == "img",
                "cover file written after retry");

            var failing = new TcpListener(IPAddress.Loopback, 0);
            failing.Start();
            int failPort = ((IPEndPoint)failing.LocalEndpoint).Port;
            int failRequests = 0;
            var failCts = new CancellationTokenSource();
            var failServer = Task.Run(async () =>
            {
                try
                {
                    while (!failCts.IsCancellationRequested)
                    {
                        using var client = await failing.AcceptTcpClientAsync(failCts.Token);
                        Interlocked.Increment(ref failRequests);
                        using var stream = client.GetStream();
                        var buffer = new byte[4096];
                        _ = await stream.ReadAsync(buffer);
                        byte[] response = Encoding.ASCII.GetBytes(
                            "HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(response);
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                }
            });
            string? failError = await KugouWireSession.CoverAsync(
                $"http://127.0.0.1:{failPort}/x.jpg", Path.Combine(dir, "fail.png"), CancellationToken.None);
            Equal(failError, "http: status code 500", "cover persistent 500 returns error");
            Equal(failRequests, 3, "cover retries at most twice");
            failCts.Cancel();
            failing.Stop();
            await failServer;
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}

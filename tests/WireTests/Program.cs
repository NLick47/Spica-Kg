using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        ProfileConstants();
        Signature();
        Mid();
        Aes();
        Rsa();
        PercentEncoding();
        Qr();
        CanonicalJson();
        PlaylistCrypto();
        FinishAuthMerge();
        await HttpWire();
        await TrackerWire();
        await CoverRetry();
        CheckInSpecs();
        PlayUrlSpecs();
        Lyrics();
        LyricSearchSpecs();
        PlaylistAddSpecs();
        PlaylistSongFields();
        DiscoverFields();
        return _failures == 0 ? 0 : 1;
    }

    private static void Md5Vectors()
    {
        Equal(KugouProtocol.Md5Str(""), "", "md5 empty");
        Equal(KugouProtocol.Md5Str("abc"), "900150983cd24fb0d6963f7d28e17f72", "md5 abc");
        Equal(KugouProtocol.Md5Str("你好"), "7eca689f0d3389d9dea66ae112e5cfd7", "md5 utf8");
    }

    private static void ProfileConstants()
    {
        Equal(KugouClientProfile.AppId, "3116", "profile appid");
        Equal(KugouClientProfile.ClientVersion, "11640", "profile clientver");
        Equal(KugouClientProfile.ProtocolVersion, "11640", "profile protocol version");
        Equal(KugouClientProfile.UserAgent, "Android15-AndroidPhone-11640-201-0-NetMusic-wifi", "profile user agent");
        Equal(KugouClientProfile.KgUserAgent, "AndroidPhone-11640-kugoumusic-107", "profile kg user agent");
        Equal(KugouClientProfile.LiteSalt, "LnT6xpN3khm36zse0QzvmgTZ3waWdRSA", "profile lite salt");
        Equal(KugouClientProfile.V5KeySalt, "185672dd44712f60bb1736df5a377e82", "profile v5 key salt");
        Equal(KugouClientProfile.WebSalt, "NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt", "profile web salt");
        Equal(KugouClientProfile.Pid, "411", "profile pid");
        Equal(KugouClientProfile.PidVersion, "3001", "profile pidversion");
        Equal(KugouClientProfile.PageId, "967177915", "profile page id");
        Equal(KugouClientProfile.PPageId, "356753938,823673182,967485191", "profile ppage id");
        Equal(KugouClientProfile.TrackerPath, "/tracker/v5/url", "profile tracker path");
        Equal(KugouClientProfile.FreeListenHost, "http://trackercdn.kugou.com", "profile free listen host");
        Equal(KugouClientProfile.GuestPlayUrlPath, "/v5/url", "profile guest play path");
        Equal(KugouClientProfile.GuestPlayUrlRouter, "trackercdn.kugou.com", "profile guest router");
        Equal(KugouClientProfile.GuestClientVersion, "11430", "profile guest clientver");
        Equal(KugouClientProfile.GuestProtocolVersion, "11430", "profile guest protocol version");
    }

    private static void Signature()
    {
        var parameters = new List<(string, string)> { ("b", "2"), ("a", "1") };
        string expected = KugouProtocol.Md5Str(
            KugouClientProfile.LiteSalt + "a=1b=2{\"x\":1}" + KugouClientProfile.LiteSalt);
        Equal(KugouProtocol.Sign(KugouClientProfile.LiteSalt, parameters, "{\"x\":1}"), expected, "sign with body");
        string empty = KugouProtocol.Md5Str(KugouClientProfile.LiteSalt + "a=1b=2" + KugouClientProfile.LiteSalt);
        Equal(KugouProtocol.Sign(KugouClientProfile.LiteSalt, parameters, ""), empty, "sign no body");
        Equal(KugouProtocol.DefaultKey("1700000000"),
            KugouProtocol.Md5Str("3116" + KugouClientProfile.LiteSalt + "11640" + "1700000000"),
            "default client key uses profile identity");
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
        string url = KugouClientProfile.QrText + "qrcode=dfb0a56fc0ed3a4d39a552a8feeb87621001";
        var (size, modules) = KugouProtocol.QrMatrix(url);
        Equal(modules.Length, size * size, "qr module count");
        Check(size >= 41 && size <= 177, $"qr size sane ({size})");
        int at(int row, int col) => modules[row * size + col];
        Check(at(0, 0) == '1' && at(0, size - 1) == '1' && at(size - 1, 0) == '1', "qr finder corners dark");
        Check(at(1, 1) == '0' && at(1, size - 2) == '0' && at(size - 2, 1) == '0', "qr finder inner light");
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
        var claim = KugouMusicBackend.DailyVipClaimSpec();
        Check(claim.Method == "POST" && claim.Path == "/youth/v1/recharge/receive_vip_listen_song",
            "daily vip claim endpoint");
        Check(claim.Params.Count == 0 && claim.Body is null, "daily vip claim sends no business params or body");

        using var claimedDoc = JsonDocument.Parse("{\"status\":1,\"error_code\":0}");
        var claimed = KugouMusicBackend.ParseClaimResult(claimedDoc.RootElement);
        Check(claimed.New && !claimed.Already && claimed.Message.Length > 0, "claim status 1 parsed as claimed");

        using var duplicateDoc = JsonDocument.Parse("{\"status\":0,\"error_code\":131001}");
        var duplicate = KugouMusicBackend.ParseClaimResult(duplicateDoc.RootElement);
        Check(!duplicate.New && duplicate.Already, "claim 131001 parsed as already claimed");

        using var noListenDoc = JsonDocument.Parse("{\"status\":0,\"error_code\":130011,\"error_msg\":\"没有听歌记录\"}");
        var noListen = KugouMusicBackend.ParseClaimResult(noListenDoc.RootElement);
        Check(!noListen.New && !noListen.Already && noListen.Message == "没有听歌记录",
            "claim 130011 parsed as missing listen record");
    }

    private static void PlayUrlSpecs()
    {
        Check(QualityTier.Normalize("best") == QualityTier.HiRes && QualityTier.Label("best") == "Hi-Res",
            "旧最高音质选项映射回 Hi-Res");
        string[] hiResChain = KugouMusicBackend.QualityFallbackChain(QualityTier.HiRes);
        Check(hiResChain.Length == 4 && hiResChain[0] == "high" && hiResChain[1] == "flac"
            && hiResChain[2] == "320" && hiResChain[3] == "128", "Hi-Res 按歌曲逐级回退到可用档位");
        var song = new Song("998877", "Song", "Artist", "Album", 200, "", "FLAC", "", "", 0, false,
            "ABCDEF", "12345", "");

        var guest = KugouMusicBackend.GuestPlayUrlSpec(song, "128");
        Equal(guest.Method, "GET", "guest play url method");
        Equal(guest.Base, KugouClientProfile.Gateway, "guest play url base");
        Equal(guest.Path, "/v5/url", "guest play url path");
        Equal(guest.Router, "trackercdn.kugou.com", "guest play url router");
        Equal(guest.Sign, WireSign.V5, "guest play url sign v5");
        Check(guest.Params.Contains(("hash", "abcdef")), "guest play url lowercase hash");
        Check(guest.Params.Contains(("album_id", "12345")), "guest play url album id");
        Check(guest.Params.Contains(("album_audio_id", "998877")), "guest play url album audio id");
        Check(guest.Params.Contains(("kcard", "0")), "guest play url kcard param");
        Check(guest.Params.Contains(("quality", "128")), "guest play url quality param");
        Check(guest.Params.Contains(("version", "11430")), "guest play url legacy version");
        Check(guest.Params.Contains(("clientver", "11430")), "guest play url legacy clientver");
        Check(!guest.Params.Contains(("version", "11640"))
            && !guest.Params.Contains(("clientver", "11640")), "guest play url stays off signed-in profile version");

        var guestInvalidIds = KugouMusicBackend.GuestPlayUrlSpec(
            song with { AlbumId = "x", Id = "y" }, "128");
        Check(guestInvalidIds.Params.Contains(("album_id", "0"))
            && guestInvalidIds.Params.Contains(("album_audio_id", "0")),
            "guest play url invalid ids become 0");

        var signed = KugouMusicBackend.SignedPlayUrlSpec(song, "flac");
        Equal(signed.Method, "GET", "signed play url method");
        Equal(signed.Base, KugouClientProfile.Gateway, "signed play url base");
        Equal(signed.Path, "/tracker/v5/url", "signed play url path");
        Check(signed.Router is null, "signed play url no router");
        Equal(signed.Sign, WireSign.V5, "signed play url sign v5");
        Check(signed.Params.Contains(("hash", "abcdef")), "signed play url lowercase hash");
        Check(signed.Params.Contains(("album_id", "12345")), "signed play url album id");
        Check(signed.Params.Contains(("album_audio_id", "998877")), "signed play url album audio id");
        Check(signed.Params.Contains(("quality", "flac")), "signed play url quality param");
        Check(signed.Params.Contains(("version", "11640")), "signed play url version");
        Check(signed.Params.Contains(("pid", "411")), "signed play url pid");
        Check(signed.Params.Contains(("pidversion", "3001")), "signed play url pidversion");
        Check(signed.Params.Contains(("page_id", "967177915")), "signed play url page id");
        Check(signed.Params.Contains(("ppage_id", "356753938,823673182,967485191")), "signed play url ppage id");
        Check(signed.Params.Contains(("cmd", "26")), "signed play url cmd");
        Check(signed.Params.Contains(("ssa_flag", "is_fromtrack")), "signed play url ssa flag");
        Check(signed.Params.Contains(("behavior", "play")), "signed play url behavior");
        Check(signed.Params.Contains(("module", "")), "signed play url empty module");
        Check(signed.Params.Contains(("area_code", "1")), "signed play url area code");
        Check(signed.Params.Contains(("IsFreePart", "0")), "signed play url IsFreePart");
        Check(!signed.Params.Any(p => p.Key is "need_ogg" or "need_m"),
            "signed play url omits need_ogg/need_m");
        Check(!signed.Params.Any(p => p.Key == "key"), "signed play url key computed by wire session");

        var signedInvalidIds = KugouMusicBackend.SignedPlayUrlSpec(
            song with { AlbumId = "x", Id = "y" }, "128");
        Check(signedInvalidIds.Params.Contains(("album_id", "0"))
            && signedInvalidIds.Params.Contains(("album_audio_id", "0")),
            "signed play url invalid ids become 0");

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
        Check(verify.Method == "GET"
            && verify.Base == KugouClientProfile.FreeListenHost
            && verify.Path == "/v1/user_verify"
            && verify.Router is null
            && verify.Sign == WireSign.Default
            && verify.Params.Contains(("module_id", "51")), "auth user verify spec");
        Check(!verify.Params.Any(p => p.Key == "clientver" && p.Value == "11561"),
            "auth user verify has no legacy clientver");

        var authorization = KugouMusicBackend.TrackAuthorizationSpec("ABCD", "998877", "ua");
        Check(authorization.Method == "GET"
            && authorization.Base == KugouClientProfile.FreeListenHost
            && authorization.Path == "/v1/authorization"
            && authorization.Router is null
            && authorization.Sign == WireSign.Default
            && authorization.Params.Contains(("authorization", "ua"))
            && authorization.Params.Contains(("module_id", "51"))
            && authorization.Params.Contains(("album_audio_id", "998877"))
            && authorization.Params.Contains(("hash", "abcd")), "auth track authorization spec");
        Check(!authorization.Params.Any(p => p.Key == "clientver" && p.Value == "11561"),
            "auth track authorization has no legacy clientver");

        var authUrl = KugouMusicBackend.AuthPlayUrlSpec("ABCD", "flac", "12345", "998877", "auth", "123");
        Equal(authUrl.Base, KugouClientProfile.Gateway, "auth play url base");
        Equal(authUrl.Path, "/tracker/v5/url", "auth play url path");
        Check(authUrl.Router is null, "auth play url no router");
        Equal(authUrl.Sign, WireSign.V5, "auth play url sign v5");
        Check(authUrl.Params.Contains(("hash", "abcd"))
            && authUrl.Params.Contains(("album_id", "12345"))
            && authUrl.Params.Contains(("album_audio_id", "998877"))
            && authUrl.Params.Contains(("quality", "flac"))
            && authUrl.Params.Contains(("auth", "auth"))
            && authUrl.Params.Contains(("open_time", "123"))
            && authUrl.Params.Contains(("module_id", "51"))
            && authUrl.Params.Contains(("version", "11640"))
            && authUrl.Params.Contains(("pid", "411"))
            && authUrl.Params.Contains(("pidversion", "3001")), "auth play url spec params");
        Check(!authUrl.Params.Any(p => p.Key is "need_ogg" or "need_m" or "key"),
            "auth play url omits need_ogg/need_m/manual key");
        Check(!authUrl.Params.Any(p => p.Key == "clientver" && p.Value == "11561"),
            "auth play url has no legacy clientver");

        var regInput = new List<(string Key, string Value)> { ("b", "2"), ("a", "1") };
        Equal(KugouProtocol.SignRegister(regInput), KugouProtocol.Md5Str("1014121014"), "register signature");

        using (var session = new KugouWireSession(
            "{\"guid\":\"g123\",\"uuid\":\"u456\",\"mac\":\"m\",\"dev\":\"d\",\"dfid\":\"dfid123\"}"))
        {
            Check(session.HasDfid, "wire session restores dfid");
            Equal(session.Mid, KugouProtocol.CalcMid("g123"), "wire session stable mid from guid");
            Equal(session.Uuid, "u456", "wire session restores uuid");
            Equal(session.Dfid, "dfid123", "wire session exposes dfid");
            using var state = JsonDocument.Parse(session.StateJson());
            Equal(state.RootElement.GetProperty("dfid").GetString(), "dfid123", "wire state keeps dfid");
            Equal(state.RootElement.GetProperty("guid").GetString(), "g123", "wire state keeps guid");
            Equal(state.RootElement.GetProperty("uuid").GetString(), "u456", "wire state keeps uuid");
            using var roundTrip = new KugouWireSession(session.StateJson());
            Equal(roundTrip.Mid, session.Mid, "wire state round trip mid");
            Equal(roundTrip.Uuid, "u456", "wire state round trip uuid");
            Equal(roundTrip.Dfid, "dfid123", "wire state round trip dfid");
        }

        using (var session = new KugouWireSession("{\"guid\":\"g123\"}"))
        {
            Equal(session.Uuid, "g123", "wire session defaults uuid to guid");
            Equal(session.Mid, KugouProtocol.CalcMid("g123"), "wire session default mid uses guid");
            Check(session.Mid != KugouProtocol.CalcMid("-"), "wire session default mid is not legacy dash seed");
            Equal(session.Dfid, "-", "wire session default dfid is dash");
            using var state = JsonDocument.Parse(session.StateJsonWith("7", "tok"));
            var root = state.RootElement;
            Equal(root.GetProperty("userid").GetString(), "7", "state with keeps userid");
            Equal(root.GetProperty("token").GetString(), "tok", "state with keeps token");
            Equal(root.GetProperty("guid").GetString(), "g123", "state with keeps guid");
            Equal(root.GetProperty("uuid").GetString(), "g123", "state with keeps uuid");
            Equal(root.GetProperty("dfid").GetString(), "-", "state with keeps dfid");
        }
    }

    private static void PlaylistSongFields()
    {
        using (var doc = JsonDocument.Parse("""
        {"hash":"H1","mixsongid":32100650,"name":"周杰伦 - 晴天","remark":"《左手上篮》动画ED",
         "singerinfo":[{"name":"周杰伦","id":"3520"}],
         "albuminfo":{"name":"叶惠美","id":"966846"},"timelen":269000,"privilege":10,"album_id":"966846"}
        """))
        {
            var song = KugouMusicBackend.MapPlaylistSong(doc.RootElement);
            Equal(song.Title, "晴天", "playlist remark not used as title");
            Equal(song.Artist, "周杰伦", "playlist artist from singerinfo");
            Equal(song.Album, "叶惠美", "playlist album from albuminfo");
        }

        using (var doc = JsonDocument.Parse("""
        {"hash":"H2","mixsongid":42,"name":"林俊杰 - 可惜没如果.mp3","remark":"《…》电影主题曲",
         "timelen":269000}
        """))
        {
            var song = KugouMusicBackend.MapPlaylistSong(doc.RootElement);
            Equal(song.Title, "可惜没如果", "playlist fallback parses name and strips mp3");
            Equal(song.Artist, "林俊杰", "playlist fallback parses artist from name");
        }
    }

    private static void DiscoverFields()
    {
        using (var doc = JsonDocument.Parse("""
        {"ori_audio_name":"概念歌曲","author_name":"歌手甲、歌手乙","mixsongid":107503409,
         "hash":"abc","authors":[{"author_id":"776827","author_name":"歌手甲"}],
         "audio_info":{"hash":"ABCDEF","hash_flac":"F1","pay_type":3,"timelength_128":245054,"privilege_128":10},
         "album_info":{"album_name":"概念专辑","album_id":"8542577","sizable_cover":"http://cover"}}
        """))
        {
            var song = KugouMusicBackend.MapDiscoverSong(doc.RootElement);
            Equal(song.Id, "107503409", "discover concept song id");
            Equal(song.Title, "概念歌曲", "discover concept song uses ori_audio_name");
            Equal(song.Artist, "歌手甲、歌手乙", "discover concept song artist");
            Equal(song.Album, "概念专辑", "discover concept song album");
            Equal(song.AlbumId, "8542577", "discover concept song album id");
            Equal(song.Source, "ABCDEF", "discover concept song uses audio hash");
            Equal(song.Duration, 245, "discover concept song duration from ms");
            Equal(song.Quality, "FLAC", "discover concept song quality");
            Equal(song.Cover, "http://cover", "discover concept song cover");
            Equal(song.ArtistId, "776827", "discover concept song artist id");
            Check(song.Vip, "discover concept song vip flag");
        }

        using (var doc = JsonDocument.Parse("""
        {"songname":"新歌","author_name":"周深","album_name":"新碟","album_id":217476541,
         "album_audio_id":994545635,"hash":"93E33952","hash_flac":"447B","timelength":175000,
         "album_sizable_cover":"http://cover2","privilege":8,
         "authors":[{"author_id":169967,"author_name":"周深"}]}
        """))
        {
            var song = KugouMusicBackend.MapNewsongPublishSong(doc.RootElement);
            Equal(song.Id, "994545635", "new song publish id");
            Equal(song.Title, "新歌", "new song publish title");
            Equal(song.Artist, "周深", "new song publish artist");
            Equal(song.Album, "新碟", "new song publish album");
            Equal(song.Source, "93E33952", "new song publish hash");
            Equal(song.Duration, 175, "new song publish duration");
            Equal(song.Quality, "FLAC", "new song publish quality");
            Equal(song.Cover, "http://cover2", "new song publish cover");
            Check(!song.Vip, "new song publish vip flag");
        }

        using (var doc = JsonDocument.Parse("""
        {"songname":"器乐","singername":"作曲人","remark":"国风配乐","album_audio_id":690939435,
         "hash":"72a8","320hash":"320","sqhash":"sq","duration":158,"cover":"http://cover3",
         "privilege":8,"authors":[{"author_id":7518927,"author_name":"作曲人"}]}
        """))
        {
            var song = KugouMusicBackend.MapNewsongRecommendSong(doc.RootElement);
            Equal(song.Id, "690939435", "newsong recommend id");
            Equal(song.Title, "器乐", "newsong recommend title");
            Equal(song.Artist, "作曲人", "newsong recommend artist");
            Equal(song.Album, "国风配乐", "newsong recommend album");
            Equal(song.Duration, 158, "newsong recommend duration");
            Equal(song.Quality, "FLAC", "newsong recommend quality");
            Equal(song.Cover, "http://cover3", "newsong recommend cover");
        }

        using (var doc = JsonDocument.Parse("""
        {"songname":"缺混音ID","singername":"歌手","remark":"专辑","songid":123456,
         "hash":"ABCDEF","duration":120,"320hash":"320"}
        """))
        {
            var song = KugouMusicBackend.MapNewsongRecommendSong(doc.RootElement);
            Equal(song.Id, "ABCDEF", "newsong recommend missing album_audio_id falls back to hash, not songid");
        }

        using var session = new KugouWireSession("{\"guid\":\"g1\",\"uuid\":\"u1\"}");
        var card = KugouMusicBackend.DiscoverCardSpec(session, 3101, 8, "1700000000");
        Equal(card.Method, "POST", "discover card method");
        Equal(card.Path, "/youth/v1/song/single_card_recommend", "discover card path");
        Check(card.ClearDefaults && card.Sign == WireSign.Default, "discover card concept signing");
        Check(card.Params.Contains(("card_id", "3101")) && card.Params.Contains(("pagesize", "8"))
            && card.Params.Contains(("ver", "v2")) && card.Params.Contains(("module_id", "1"))
            && card.Params.Contains(("platform", "android")) && card.Params.Contains(("appid", "3116")),
            "discover card params");
        Equal(card.Body, "{\"source_mixsong\":\"\",\"tagid\":\"\",\"u_info\":\"\"}", "discover card body");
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

    private static void LyricSearchSpecs()
    {
        var numericSong = new Song("995881286", "小熊 (依然依然)", "金志文", "小熊 (依然依然)", 228, "",
            "128K", "", "", 0, true, "1F534AA9C430706E9A7D252FE4CE11D9", "217907363", "3067");
        var spec = KugouMusicBackend.LyricSearchSpec(numericSong, "金志文 - 小熊 (依然依然)");
        Check(spec.Params.Contains(("album_audio_id", "995881286")), "歌词搜索使用规范歌曲 ID 作为 album_audio_id");
        Check(spec.Params.Contains(("hash", "1f534aa9c430706e9a7d252fe4ce11d9")), "歌词搜索 hash 使用小写");

        var hashOnly = numericSong with { Id = "1F534AA9C430706E9A7D252FE4CE11D9" };
        Check(KugouMusicBackend.LyricSearchSpec(hashOnly, "金志文 - 小熊 (依然依然)")
                .Params.Contains(("album_audio_id", "0")), "无数字歌曲 ID 时 album_audio_id 退化为 0");

        using var fmDoc = JsonDocument.Parse("""
        {"songname":"小熊 (依然依然)","author_name":"金志文","hash":"1F534AA9C430706E9A7D252FE4CE11D9",
         "time_length":228,"album_id":"217907363","songid":123456,"mixsongid":"995881286","privilege":10,
         "singerinfo":[{"id":"3067","name":"金志文"}],"trans_param":{"union_cover":"http://cover/{size}"}}
        """);
        var mapped = KugouMusicBackend.MapPersonalFmSong(fmDoc.RootElement);
        Equal(mapped.Id, "995881286", "私人 FM 歌曲使用混音 ID 作为规范 ID");
        Equal(mapped.Source, "1F534AA9C430706E9A7D252FE4CE11D9", "私人 FM 歌曲保留 hash");
        Check(KugouMusicBackend.LyricSearchSpec(mapped, "金志文 - 小熊 (依然依然)")
                .Params.Contains(("album_audio_id", "995881286")), "私人 FM 歌词搜索使用混音 ID");

        using var fmNoMixDoc = JsonDocument.Parse("""
        {"songname":"缺混音ID","author_name":"歌手","hash":"ABCDEF","songid":123456,"time_length":120}
        """);
        var mappedNoMix = KugouMusicBackend.MapPersonalFmSong(fmNoMixDoc.RootElement);
        Equal(mappedNoMix.Id, "ABCDEF", "私人 FM 缺少混音 ID 时回退到 hash，不使用 songid");
    }

    private static void PlaylistAddSpecs()
    {
        var song = new Song("995881286", "小熊 (依然依然)", "金志文", "小熊 (依然依然)", 228, "",
            "128K", "", "", 0, true, "1F534AA9C430706E9A7D252FE4CE11D9", "217907363", "3067");
        var spec = KugouMusicBackend.AddToPlaylistSpec("list-1", song, "42", "tok");
        using var doc = JsonDocument.Parse(spec.Body ?? "{}");
        Equal(doc.RootElement.GetProperty("listid").GetString(), "list-1", "添加到歌单使用目标歌单 ID");
        var item = doc.RootElement.GetProperty("data")[0];
        Equal(item.GetProperty("mixsongid").GetInt64(), 995881286L, "添加到歌单使用规范歌曲 ID");
        Equal(item.GetProperty("album_id").GetInt64(), 217907363L, "添加到歌单使用专辑 ID");
        Equal(item.GetProperty("hash").GetString(), "1F534AA9C430706E9A7D252FE4CE11D9", "添加到歌单使用歌曲 hash");

        var hashOnly = KugouMusicBackend.AddToPlaylistSpec("list-1", song with { Id = "ABCDEF" }, "42", "tok");
        using var hashDoc = JsonDocument.Parse(hashOnly.Body ?? "{}");
        Equal(hashDoc.RootElement.GetProperty("data")[0].GetProperty("mixsongid").GetInt64(), 0L,
            "无数字歌曲 ID 时 mixsongid 为 0");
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

        using (var session = new KugouWireSession(
            "{\"userid\":\"42\",\"token\":\"tok\",\"guid\":\"g\",\"uuid\":\"u123\",\"mac\":\"m\",\"dev\":\"d\",\"dfid\":\"dfid123\"}"))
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
        var query = ParseQuery(requestLine);
        Check(query.Contains(("appid", "3116")), "wire default appid");
        Check(query.Contains(("clientver", "11640")), "wire default clientver");
        Check(query.Contains(("dfid", "dfid123")), "wire default dfid");
        Check(query.Contains(("mid", KugouProtocol.CalcMid("g"))), "wire default mid from guid");
        Check(query.Contains(("uuid", "u123")), "wire default uuid from state");
        Check(query.Contains(("userid", "42")), "wire userid param");
        Check(query.Contains(("token", "tok")), "wire token param");
        string body = "{\"page\":1,\"token\":\"tok\",\"userid\":\"42\"}";
        string expectedSignature = KugouProtocol.Sign(
            KugouClientProfile.LiteSalt, query.Where(p => p.Key != "signature").ToList(), body);
        Check(query.Contains(("signature", expectedSignature)), "wire default signature");
        Check(text.Contains("x-router: cloudlist.service.kugou.com", StringComparison.OrdinalIgnoreCase), "wire router header");
        Check(text.Contains("User-Agent: " + KugouClientProfile.UserAgent, StringComparison.Ordinal), "wire user-agent header");
        Check(text.Contains("KG-USER-AGENT: " + KugouClientProfile.KgUserAgent, StringComparison.OrdinalIgnoreCase),
            "wire kg user-agent header");
        Check(text.Contains("dfid: dfid123", StringComparison.OrdinalIgnoreCase), "wire dfid header");
        Check(text.Contains("mid: " + KugouProtocol.CalcMid("g"), StringComparison.OrdinalIgnoreCase), "wire mid header");
        Check(text.Contains("uuid: u123", StringComparison.OrdinalIgnoreCase), "wire uuid header");
        Check(text.Contains("Cookie: userid=42; token=tok; dfid=dfid123", StringComparison.Ordinal), "wire cookie header");
        Check(text.Contains("kg-tid: 36", StringComparison.Ordinal), "wire custom header");
        Check(text.Contains("\r\n\r\n" + body, StringComparison.Ordinal), "wire canonical body");

        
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

        var bigListener = new TcpListener(IPAddress.Loopback, 0);
        bigListener.Start();
        int bigPort = ((IPEndPoint)bigListener.LocalEndpoint).Port;
        const int BigBodyBytes = 20 * 1024 * 1024;
        long bigWritten = 0;
        var bigServer = Task.Run(async () =>
        {
            using var client = await bigListener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var requestBuffer = new byte[8192];
            _ = await stream.ReadAsync(requestBuffer);
            byte[] head = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head);
            var chunk = new byte[64 * 1024];
            Array.Fill(chunk, (byte)'x');
            try
            {
                while (bigWritten < BigBodyBytes)
                {
                    int n = (int)Math.Min(chunk.Length, BigBodyBytes - bigWritten);
                    await stream.WriteAsync(chunk.AsMemory(0, n));
                    bigWritten += n;
                }
            }
            catch
            {
            }
        });
        using (var big = new KugouWireSession("{}"))
        {
            bool tooLarge = false;
            try
            {
                await big.RequestAsync(new WireRequest { Base = $"http://127.0.0.1:{bigPort}", Path = "/big" },
                    CancellationToken.None);
            }
            catch (BackendException ex)
            {
                tooLarge = ex.Message.Contains("response too large", StringComparison.Ordinal);
            }
            Check(tooLarge, "oversized streaming response rejected");
        }
        await bigServer;
        bigListener.Stop();
        Check(bigWritten < BigBodyBytes, $"oversized response stops reading at the limit ({bigWritten})");
    }

    private static List<(string Key, string Value)> ParseQuery(string requestLine)
    {
        var result = new List<(string Key, string Value)>();
        int question = requestLine.IndexOf('?');
        int end = requestLine.LastIndexOf(' ');
        if (question < 0 || end <= question) return result;
        string query = requestLine[(question + 1)..end];
        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            string key = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
            string value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..]);
            result.Add((key, value));
        }
        return result;
    }

    private static async Task TrackerWire()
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
            while (accumulated.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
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

        var song = new Song("998877", "Song", "Artist", "Album", 200, "", "FLAC", "", "", 0, false,
            "ABCDEF", "12345", "");
        using (var session = new KugouWireSession(
            "{\"userid\":\"42\",\"token\":\"tok\",\"guid\":\"guid-1\",\"uuid\":\"uuid-1\",\"mac\":\"m\",\"dev\":\"d\",\"dfid\":\"dfid-1\"}"))
        {
            var request = KugouMusicBackend.SignedPlayUrlSpec(song, "flac");
            request.Base = $"http://127.0.0.1:{port}";
            using var doc = await session.RequestAsync(request, CancellationToken.None);
            Equal(doc.RootElement.GetProperty("status").GetInt32(), 1, "tracker wire response parsed");
        }
        await server;
        listener.Stop();

        string text = received ?? "";
        int lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
        string requestLine = text[..lineEnd];
        Check(requestLine.StartsWith("GET /tracker/v5/url?", StringComparison.Ordinal), "tracker request path");
        Check(!text.Contains("x-router:", StringComparison.OrdinalIgnoreCase), "tracker request has no x-router");
        Check(text.Contains("User-Agent: " + KugouClientProfile.UserAgent, StringComparison.Ordinal),
            "tracker user-agent header");
        Check(text.Contains("KG-USER-AGENT: " + KugouClientProfile.KgUserAgent, StringComparison.OrdinalIgnoreCase),
            "tracker kg user-agent header");
        var query = ParseQuery(requestLine);
        Check(query.Contains(("appid", "3116")), "tracker injected appid");
        Check(query.Contains(("clientver", "11640")), "tracker injected clientver");
        Check(query.Contains(("dfid", "dfid-1")), "tracker injected dfid");
        string mid = KugouProtocol.CalcMid("guid-1");
        Check(query.Contains(("mid", mid)), "tracker injected mid");
        Check(query.Contains(("uuid", "uuid-1")), "tracker injected uuid");
        Check(query.Contains(("userid", "42")), "tracker injected userid");
        Check(query.Contains(("token", "tok")), "tracker injected token");
        Check(query.Contains(("version", "11640")), "tracker version param");
        Check(query.Contains(("pid", "411")), "tracker pid param");
        Check(query.Contains(("pidversion", "3001")), "tracker pidversion param");
        Check(!query.Any(p => p.Key is "need_ogg" or "need_m"), "tracker omits need_ogg/need_m");
        string expectedKey = KugouProtocol.Md5Str(
            "abcdef" + KugouClientProfile.V5KeySalt + "3116" + mid + "42");
        Check(query.Contains(("key", expectedKey)), "tracker V5 key");
        string expectedSignature = KugouProtocol.Sign(
            KugouClientProfile.LiteSalt, query.Where(p => p.Key != "signature").ToList(), "");
        Check(query.Contains(("signature", expectedSignature)), "tracker default signature");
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

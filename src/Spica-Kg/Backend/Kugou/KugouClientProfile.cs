namespace SpicaKg.Backend.Kugou;

/// <summary>
/// Single source of truth for the Kugou Concept Edition Android client identity
/// (APK v5.3.4, com.kugou.android.lite, versionCode/clientver 11640) and its
/// service endpoints. Crypto/hash helpers stay in <see cref="KugouProtocol"/>.
/// </summary>
internal static class KugouClientProfile
{
    // Latest Concept Edition Android client identity.
    public const string AppId = "3116";
    public const string ClientVersion = "11640";
    public const string ProtocolVersion = "11640";
    public const string UserAgent = "Android15-AndroidPhone-11640-201-0-NetMusic-wifi";
    public const string KgUserAgent = "AndroidPhone-11640-kugoumusic-107";

    public const string LiteSalt = "LnT6xpN3khm36zse0QzvmgTZ3waWdRSA";
    public const string V5KeySalt = "185672dd44712f60bb1736df5a377e82";
    public const string WebSalt = "NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt";

    public const string Pid = "411";
    public const string PidVersion = "3001";
    public const string PageId = "967177915";
    public const string PPageId = "356753938,823673182,967485191";

    // Service hosts and routers.
    public const string Gateway = "https://gateway.kugou.com";
    public const string LoginHost = "http://login.user.kugou.com";
    public const string LoginRouter = "login.user.kugou.com";
    public const string DailyRouter = "everydayrec.service.kugou.com";
    public const string WebHost = "https://login-user.kugou.com";
    public const string DeletePlaylistRouter = "cloudlist.service.kugou.com";
    public const string DeviceRegisterHost = "https://userservice.kugou.com";
    public const string LyricsHost = "https://lyrics.kugou.com";
    public const string OpenApiHost = "https://openapi.kugou.com";
    public const string OpenApiRouter = "openapi.kugou.com";

    // Signed-in playback tracker and free-listen auth endpoints.
    public const string TrackerPath = "/tracker/v5/url";
    public const string FreeListenHost = "http://trackercdn.kugou.com";
    public const string UserVerifyPath = "/v1/user_verify";
    public const string AuthorizationPath = "/v1/authorization";
    public const string FreeListenModuleId = "51";

    // Pre-login QR bootstrap keeps its web identity as an explicit exception.
    public const string QrBootstrapAppId = "1001";
    public const string QrBootstrapClientVersion = "11040";
    public const string QrBootstrapSrcAppId = "2919";
    public const string QrText = "https://h5.kugou.com/apps/loginQRCode/html/index.html?appid=" + AppId + "&";

    // Guest (unauthenticated) playback stays on the isolated legacy trackercdn route.
    public const string GuestPlayUrlPath = "/v5/url";
    public const string GuestPlayUrlRouter = "trackercdn.kugou.com";
    public const string GuestClientVersion = "11430";
    public const string GuestProtocolVersion = "11430";
    public const string GuestQuality = "128";
}

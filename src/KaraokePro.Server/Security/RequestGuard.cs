using System.Net;
using KaraokePro.Core.Devices;
using KaraokePro.Server.Api;
using KaraokePro.Server.Discovery;

namespace KaraokePro.Server.Security;

/// <summary>
/// Porta de entrada de todas as requisições:
/// 1. só responde por nomes que são deste PC (barra DNS rebinding, em que um site da internet
///    aponta o próprio domínio para o endereço do servidor);
/// 2. recusa alterações e WebSocket que venham de outra origem (barra CSRF);
/// 3. identifica o aparelho pelo cookie e aplica a regra de acesso do endpoint.
/// </summary>
public sealed class RequestGuard(RequestDelegate next, ILogger<RequestGuard> log)
{
    public const string CookieName = "karaoke_device";

    /// <summary>
    /// A televisão tem cookie próprio. Painel e TV do mesmo PC compartilham o endereço e, com um
    /// cookie só, um tiraria o acesso do outro.
    /// </summary>
    public const string TvCookieName = "karaoke_tv";

    public async Task InvokeAsync(HttpContext context, DeviceDirectory devices, ServerAddresses addresses)
    {
        var request = context.Request;
        if (!addresses.IsOwnHost(request.Host.Host))
        {
            log.LogWarning("Requisição recusada: host desconhecido {Host} vindo de {Address}", request.Host.Host, context.Connection.RemoteIpAddress);
            await ApiErrors.Write(context, StatusCodes.Status421MisdirectedRequest, "host_desconhecido", "Este endereço não pertence ao servidor de karaokê.");
            return;
        }

        SetSecurityHeaders(context, addresses);

        var isSocket = context.WebSockets.IsWebSocketRequest;
        if ((isSocket || !IsSafeMethod(request.Method)) && !IsSameOrigin(request))
        {
            log.LogWarning("Requisição recusada: origem {Origin} tentando {Method} {Path}", request.Headers.Origin.ToString(), request.Method, request.Path);
            await ApiErrors.Write(context, StatusCodes.Status403Forbidden, "origem_recusada", "Requisição recusada: veio de outro site.");
            return;
        }

        var address = context.Connection.RemoteIpAddress?.ToString();
        var asTv = IsTvRequest(request);
        var device = devices.Authenticate(request.Cookies[asTv ? TvCookieName : CookieName], address);
        if (device is null && !asTv)
        {
            // Vídeos e capas pedidos pela página da televisão chegam sem o "?as=tv".
            device = devices.Authenticate(request.Cookies[TvCookieName], address);
        }

        if (device is not null)
        {
            context.SetDevice(DeviceIdentity.From(device));
        }

        var endpoint = context.GetEndpoint();
        if (endpoint is not null)
        {
            var rule = endpoint.Metadata.GetMetadata<AccessRule>();
            if (rule is null)
            {
                log.LogError("O endpoint {Endpoint} não declarou regra de acesso e foi bloqueado", endpoint.DisplayName);
                await ApiErrors.Write(context, StatusCodes.Status403Forbidden, "sem_regra", "Acesso bloqueado.");
                return;
            }

            if (!rule.Permits(context.FindDevice()))
            {
                await (device is null
                    ? ApiErrors.Write(context, StatusCodes.Status401Unauthorized, "nao_pareado", "Conecte este aparelho com o QR Code ou o PIN.")
                    : ApiErrors.Write(context, StatusCodes.Status403Forbidden, "sem_permissao", NeedsRole(rule.Minimum)));
                return;
            }
        }

        await next(context);
    }

    internal static bool IsTvRequest(HttpRequest request) => request.Query["as"] == "tv";

    public static void WriteCookie(HttpContext context, string token) => context.Response.Cookies.Append(IsTvRequest(context.Request) ? TvCookieName : CookieName, token, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps,
        IsEssential = true,
        Path = "/",
        MaxAge = TimeSpan.FromDays(400),
    });

    internal static bool IsSameOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0)
        {
            // Sem Origin não é navegador (ou é navegação direta). O cabeçalho Sec-Fetch-Site,
            // quando existe, ainda denuncia um pedido vindo de outro site.
            var site = request.Headers["Sec-Fetch-Site"].ToString();
            return site is "" or "same-origin" or "none";
        }

        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Authority, NormalizeAuthority(request), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeAuthority(HttpRequest request)
        => Uri.TryCreate($"{request.Scheme}://{request.Host.Value}", UriKind.Absolute, out var uri) ? uri.Authority : request.Host.Value ?? "";

    private static bool IsSafeMethod(string method) => HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);

    private static string NeedsRole(DeviceRole? role) => role switch
    {
        DeviceRole.Admin => "Só um administrador pode fazer isso.",
        DeviceRole.Operator => "Este aparelho está como convidado. Peça para liberarem o controle.",
        _ => "Este aparelho não tem permissão para isso.",
    };

    private static void SetSecurityHeaders(HttpContext context, ServerAddresses addresses)
    {
        var headers = context.Response.Headers;
        var host = context.Request.Host.Value;
        var stable = addresses.UrlFor(addresses.LocalName) + (addresses.HttpsPort is null ? "" : " " + addresses.UrlFor(addresses.LocalName, https: true));
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), geolocation=(), microphone=()";
        headers.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self' data: blob:; media-src 'self' blob:; style-src 'self' 'unsafe-inline'; " +
            $"font-src 'self'; script-src 'self'; connect-src 'self' ws://{host} wss://{host} {stable}; " +
            "object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    }
}

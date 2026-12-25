using KaraokePro.Core.Settings;

namespace KaraokePro.Server.Api;

/// <summary>Corpo de erro único da API: um código estável e uma mensagem pronta para mostrar.</summary>
public sealed record ApiError(string Error, string Message, double? RetryAfterSeconds = null);

public static class ApiErrors
{
    public static Task Write(HttpContext context, int status, string code, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new ApiError(code, message), SettingsStore.Json, context.RequestAborted);
    }

    public static IResult NotFound(string message) => Results.Json(new ApiError("nao_encontrado", message), SettingsStore.Json, statusCode: StatusCodes.Status404NotFound);

    public static IResult Invalid(string message) => Results.Json(new ApiError("invalido", message), SettingsStore.Json, statusCode: StatusCodes.Status400BadRequest);

    public static IResult Conflict(string message) => Results.Json(new ApiError("conflito", message), SettingsStore.Json, statusCode: StatusCodes.Status409Conflict);

    public static IResult Forbidden(string message) => Results.Json(new ApiError("sem_permissao", message), SettingsStore.Json, statusCode: StatusCodes.Status403Forbidden);
}

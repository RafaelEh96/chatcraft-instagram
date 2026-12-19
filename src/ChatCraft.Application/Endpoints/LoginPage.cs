using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;

namespace ChatCraft.Application.Endpoints;

internal static class LoginPage
{
    private static readonly string Template = ReadTemplate();

    private static string ReadTemplate()
    {
        using var stream = typeof(LoginPage).Assembly.GetManifestResourceStream("ChatCraft.Login.html")
            ?? throw new InvalidOperationException("Página de login ausente.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static IResult Render(HttpContext context, IAntiforgery antiforgery, IConfiguration config,
        string? error = null, int status = 200)
    {
        var token = antiforgery.GetAndStoreTokens(context).RequestToken;
        var front = Uri.TryCreate(config["Frontend:PanelUrl"], UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Authority) : "";
        var html = Template.Replace("{{front}}", HtmlEncoder.Default.Encode(front), StringComparison.Ordinal)
            .Replace("{{token}}", HtmlEncoder.Default.Encode(token ?? ""), StringComparison.Ordinal)
            .Replace("{{error}}", error is null ? "" : $"<p class=\"error\" role=\"alert\">{HtmlEncoder.Default.Encode(error)}</p>", StringComparison.Ordinal);
        return Results.Content(html, "text/html; charset=utf-8", statusCode: status);
    }
}

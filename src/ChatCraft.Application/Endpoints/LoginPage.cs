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
        var signup = context.Request.Path == "/auth/cadastro";
        var invited = context.Request.Query["convite"] == "1";
        var form = context.Request.HasFormContentType && context.Request.Method == "POST"
            ? context.Features.Get<Microsoft.AspNetCore.Http.Features.IFormFeature>()?.Form : null;
        var action = signup ? invited ? "/auth/cadastro?convite=1" : "/auth/cadastro" : "/auth/login";
        var choice = invited
            ? """<a href="/auth/cadastro">Nova empresa</a><strong>Tenho um convite</strong>"""
            : """<strong>Nova empresa</strong><a href="/auth/cadastro?convite=1">Tenho um convite</a>""";
        var company = invited
            ? """<label for="invite">Código de convite</label><div class="field"><input id="invite" name="invite" required autocomplete="off" placeholder="Cole o código da sua equipe"></div>"""
            : """<label for="company">Nome da empresa</label><div class="field"><input id="company" name="company" required minlength="2" maxlength="100" value="{{companyName}}" placeholder="Ex. Estúdio Aurora"></div>""";
        var html = Template.Replace("{{front}}", HtmlEncoder.Default.Encode(front), StringComparison.Ordinal)
            .Replace("{{token}}", HtmlEncoder.Default.Encode(token ?? ""), StringComparison.Ordinal)
            .Replace("{{title}}", signup ? "Criar conta" : "Entrar", StringComparison.Ordinal)
            .Replace("{{mode}}", signup ? "signup" : "", StringComparison.Ordinal)
            .Replace("{{action}}", action, StringComparison.Ordinal)
            .Replace("{{intro}}", signup
                ? """<div class="first-step">Passo 1 de 3</div><h1>Crie sua conta</h1><p>Depois, conecte o Instagram da empresa pela Meta.</p>"""
                : "<h1>Boas-vindas de volta!</h1><p>Entre para gerenciar suas automações do Instagram.</p>", StringComparison.Ordinal)
            .Replace("{{company}}", signup ? $"<div class=\"choice\">{choice}</div>{company}" : "", StringComparison.Ordinal)
            .Replace("{{autocomplete}}", signup ? "new-password" : "current-password", StringComparison.Ordinal)
            .Replace("{{limits}}", signup ? "minlength=15 maxlength=128" : "", StringComparison.Ordinal)
            .Replace("{{hint}}", signup ? "<small>Use 15 ou mais caracteres. Experimente uma frase fácil de lembrar.</small>" : "", StringComparison.Ordinal)
            .Replace("{{submit}}", signup ? "Criar conta e continuar" : "Entrar no painel", StringComparison.Ordinal)
            .Replace("{{alternate}}", signup
                ? """<div class="alternate">Já tem uma conta? <a href="/auth/login">Entrar</a></div>"""
                : """<div class="alternate">Primeiro acesso? <a href="/auth/cadastro">Criar conta</a></div>""", StringComparison.Ordinal)
            .Replace("{{error}}", error is null ? "" : $"<p class=\"error\" role=\"alert\">{HtmlEncoder.Default.Encode(error)}</p>", StringComparison.Ordinal)
            .Replace("{{username}}", HtmlEncoder.Default.Encode(form?["username"].ToString() ?? ""), StringComparison.Ordinal)
            .Replace("{{companyName}}", HtmlEncoder.Default.Encode(form?["company"].ToString() ?? ""), StringComparison.Ordinal);
        return Results.Content(html, "text/html; charset=utf-8", statusCode: status);
    }
}

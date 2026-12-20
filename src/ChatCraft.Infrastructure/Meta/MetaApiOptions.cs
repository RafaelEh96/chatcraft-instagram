using Microsoft.AspNetCore.WebUtilities;

namespace ChatCraft.Infrastructure.Meta;

public sealed class MetaApiOptions
{
    public const string SectionName = "Meta";
    public string AppId { get; set; } = "";
    public string ConfigId { get; set; } = "";
    public string RedirectUri { get; set; } = "";
    public string GraphApiVersion { get; set; } = "";
    public string AppSecret { get; set; } = "";
    public string WebhookVerifyToken { get; set; } = "";
    public string LoginBaseUrl { get; set; } = "https://www.facebook.com";
    public string OAuthTokenPath { get; set; } = "oauth/access_token";
    public string AssignedAccountsPath { get; set; } = "me/assigned_instagram_accounts";
    public string SubscribePathTemplate { get; set; } = "{accountId}/subscribed_apps";
    public string PrivateRepliesPathTemplate { get; set; } = "{accountId}/messages";
    public string MessagesPathTemplate { get; set; } = "{accountId}/messages";
    public string CommentPathTemplate { get; set; } = "{commentId}";
    public string FollowerStatusPathTemplate { get; set; } = "{igsid}?fields=is_user_follow_business";
    public bool QuickRepliesValidated { get; set; }
    public bool FollowerLookupValidated { get; set; }

    public bool CanConnect
    {
        get
        {
            if (string.IsNullOrWhiteSpace(AppSecret) || string.IsNullOrWhiteSpace(WebhookVerifyToken)) return false;
            try { _ = CreateOAuthUri("check"); return true; }
            catch (Exception ex) when (ex is InvalidOperationException or UriFormatException) { return false; }
        }
    }

    public Uri GraphBaseUri
    {
        get
        {
            EnsureGraphVersion();
            return new Uri($"https://graph.facebook.com/{GraphApiVersion.Trim('/')}/");
        }
    }

    public Uri CreateOAuthUri(string state)
    {
        EnsureRequired(AppId, "Meta:AppId"); EnsureRequired(ConfigId, "Meta:ConfigId");
        if (!Uri.TryCreate(RedirectUri, UriKind.Absolute, out var redirect) || redirect.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Meta:RedirectUri deve ser uma URL HTTPS absoluta.");
        EnsureGraphVersion();
        var loginBase = new Uri(LoginBaseUrl.TrimEnd('/') + "/");
        if (loginBase.Scheme != Uri.UriSchemeHttps || loginBase.Host != "www.facebook.com")
            throw new InvalidOperationException("Meta:LoginBaseUrl precisa usar o domínio HTTPS www.facebook.com.");
        var uri = new Uri(loginBase, $"{GraphApiVersion.Trim('/')}/dialog/oauth");
        return new Uri(QueryHelpers.AddQueryString(uri.ToString(), new Dictionary<string, string?>
        {
            ["client_id"] = AppId, ["config_id"] = ConfigId, ["redirect_uri"] = redirect.ToString(),
            ["response_type"] = "code", ["state"] = state
        }));
    }

    public string ExpandPath(string template, params (string Key, string Value)[] values)
    {
        var path = template;
        foreach (var (key, value) in values) path = path.Replace("{" + key + "}", Uri.EscapeDataString(value), StringComparison.Ordinal);
        if (string.IsNullOrWhiteSpace(path) || Uri.TryCreate(path, UriKind.Absolute, out _) || path.StartsWith('/') || path.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException("Os caminhos da Graph API precisam ser relativos e não podem sair da versão configurada.");
        return path;
    }

    private void EnsureGraphVersion()
    {
        if (string.IsNullOrWhiteSpace(GraphApiVersion) || !System.Text.RegularExpressions.Regex.IsMatch(GraphApiVersion, "^v[0-9]+\\.[0-9]+$"))
            throw new InvalidOperationException("Meta:GraphApiVersion deve seguir o formato vNN.N.");
    }
    private static void EnsureRequired(string value, string name)
    { if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException($"{name} não está configurado."); }
}

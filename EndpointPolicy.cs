namespace ThoughtFlow;

/// <summary>Validates and normalizes Ollama endpoints before they are stored or used.</summary>
internal static class EndpointPolicy
{
    public const string LocalDefault = "http://localhost:11434";

    public static bool TryNormalize(string? value, out string endpoint, out string error)
    {
        endpoint = string.Empty;
        error = "Enter a valid Ollama address using HTTP or HTTPS.";

        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(uri.Host))
            return false;

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.Query))
        {
            error = "The Ollama address can’t include credentials, a query string, or a fragment.";
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            error = "For privacy, non-local Ollama servers must use HTTPS. HTTP is allowed only for this device (localhost).";
            return false;
        }

        endpoint = uri.AbsoluteUri.TrimEnd('/');
        return true;
    }

    public static string RequireValid(string? value)
    {
        if (!TryNormalize(value, out var endpoint, out var error))
            throw new InvalidOperationException(error);
        return endpoint;
    }
}

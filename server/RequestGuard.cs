namespace MusicWorld;
public static class RequestGuard
{
    public const string Origin="http://127.0.0.1:8765";
    public static bool Allow(string host,string method,string? origin,string? site)
    {
        if(!string.Equals(host,"127.0.0.1:8765",StringComparison.Ordinal))return false;
        if(origin is not null)return origin==Origin;
        return method=="GET"&&site=="same-origin";
    }
    // Public web files allow ordinary cross-site document navigation; this grants no API access.
    // Fetch metadata is deliberately not a condition here. An explicit foreign/null Origin is still refused.
    public static bool AllowStatic(string host,string method,string? origin)
    {
        return host=="127.0.0.1:8765"&&(method=="GET"||method=="HEAD")&&(origin is null||origin==Origin);
    }
}
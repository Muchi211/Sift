namespace Sift;

// Only used on explicit copies. Navigation, history and bookmarks keep the
// original bytes, including the order and encoding of repeated parameters.
public static class LinkTools
{
    public static string CleanCopy(string address)
    {
        int query = address.IndexOf('?');
        int fragment = address.IndexOf('#');
        if (query < 0 || (fragment >= 0 && fragment < query) || !Navigation.Web(address)) return address;
        if (fragment < 0) fragment = address.Length;
        var parts = address[(query + 1)..fragment].Split('&');
        int n = 0;
        foreach (var item in parts)
        {
            int end = item.IndexOf('=');
            string name = Uri.UnescapeDataString(end < 0 ? item : item[..end]).ToLowerInvariant();
            // Avoid rewriting signed download URLs and authentication callbacks.
            if (name is "sig" or "signature" or "token" or "access_token" or "code" or "state" or
                "oauth_signature" or "x-amz-signature" or "x-goog-signature") return address;
            if (name is "utm_source" or "utm_medium" or "utm_campaign" or "utm_term" or "utm_content" or
                "utm_id" or "utm_source_platform" or "utm_creative_format" or "utm_marketing_tactic" or
                "fbclid" or "gclid" or "dclid" or "msclkid" or "twclid" or "ttclid" or "gbraid" or "wbraid" or
                "mc_cid" or "mc_eid" or "igshid" or "srsltid") continue;
            parts[n++] = item;
        }
        if (n == parts.Length) return address;
        return address[..query] + (n == 0 ? "" : "?" + string.Join("&", parts, 0, n)) + address[fragment..];
    }
}

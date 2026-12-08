namespace JobMatchAI.Web.Services;

/// <summary>
/// Sends the visitor's IP address to the career API in X-Forwarded-For. Every API call comes from this
/// website, so without it the API's per-address limits (such as 30 sign-in attempts a minute) would be
/// shared by all visitors. The header is always replaced, never copied from the browser's request.
/// </summary>
public sealed class ForwardClientAddress(IHttpContextAccessor context) : DelegatingHandler
{
    public const string Header = "X-Forwarded-For";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Remove(Header);
        var address = context.HttpContext?.Connection.RemoteIpAddress;
        if (address != null)
            request.Headers.TryAddWithoutValidation(Header, (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString());
        return base.SendAsync(request, cancellationToken);
    }
}

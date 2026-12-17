using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WebAPI.Helpers
{
    /// <summary>
    /// Some app screens send a JSON body that was stringified twice (a JSON *string* that contains the object).
    /// This handler unwraps it so controllers always receive a normal JSON object, whichever way the client sends it.
    /// </summary>
    public class JsonBodyUnwrapHandler : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = request.Content;
            string mediaType = content == null || content.Headers.ContentType == null ? null : content.Headers.ContentType.MediaType;

            if (mediaType != null && mediaType.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string body = await content.ReadAsStringAsync().ConfigureAwait(false);
                string trimmed = body == null ? "" : body.TrimStart();

                if (trimmed.StartsWith("\""))
                {
                    try
                    {
                        JToken token = JToken.Parse(body);
                        string inner = token.Type == JTokenType.String ? (string)token : null;
                        if (inner != null && inner.TrimStart().StartsWith("{"))
                            request.Content = new StringContent(inner, Encoding.UTF8, "application/json");
                    }
                    catch (Exception)
                    {
                        // Not valid JSON: leave the request untouched and let the normal pipeline reject it.
                    }
                }
            }

            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }
}

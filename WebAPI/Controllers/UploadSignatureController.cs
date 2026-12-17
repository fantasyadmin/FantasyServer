using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    public class UploadSignatureController : BaseApiController
    {
        // POST: api/UploadSignature - a signature for the caller's own profile picture upload.
        public HttpResponseMessage Post()
        {
            try
            {
                int? me = CurrentUserId;
                if (me == null) return Forbidden();
                if (!CloudinarySigner.Configured)
                    return Request.CreateResponse(HttpStatusCode.ServiceUnavailable, "Picture uploads are not configured");
                return Request.CreateResponse(HttpStatusCode.OK, CloudinarySigner.ForPlayer(me.Value), JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e) { return ServerError(e, "UploadSignature failed"); }
        }
    }
}

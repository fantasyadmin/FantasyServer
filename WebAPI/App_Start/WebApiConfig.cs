using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Http.Cors;
using System.Web.Http;

namespace WebAPI
{
    public static class WebApiConfig
    {
        public static void Register(HttpConfiguration config)
        {
            EnableCorsAttribute cors = new EnableCorsAttribute("*", "*", "*");
            config.EnableCors(cors);
            config.MessageHandlers.Add(new WebAPI.Helpers.JsonBodyUnwrapHandler());
            config.MessageHandlers.Add(new WebAPI.Helpers.JwtAuthHandler());
            config.Filters.Add(new WebAPI.Helpers.ApiAuthorizeAttribute());
            // Never send stack traces / exception details to clients, even for unhandled errors.
            config.IncludeErrorDetailPolicy = IncludeErrorDetailPolicy.Never;
            // Web API configuration and services

            // Web API routes
            config.MapHttpAttributeRoutes();

            config.Routes.MapHttpRoute(
                name: "DefaultApi",
                routeTemplate: "api/{controller}/{id}",
                defaults: new { id = RouteParameter.Optional }
            );
            config.Formatters.Remove(config.Formatters.XmlFormatter);
        }
    }
}

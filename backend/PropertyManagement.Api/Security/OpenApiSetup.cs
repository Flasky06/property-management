using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using PropertyManagement.Controllers;

namespace PropertyManagement.Security;

public static class OpenApiSetup
{
    /// <summary>
    /// Tells Swagger which endpoints need a sign-in, which gives it the Authorize button, and which can be sent again safely.
    /// </summary>
    public static IServiceCollection AddApiDocument(this IServiceCollection services) => services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Property Management API";
            document.Info.Description =
                "Errors follow RFC 9457: show `detail` to the user and let the program decide by `code`. "
                + "Records that can be edited have a `version`. Send it back with an edit, so nobody's work is overwritten. "
                + $"Every answer has an `{CorrelationId.Header}` header that is also in the server's log.";
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[JwtBearerDefaults.AuthenticationScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Paste the accessToken from POST /api/v1/auth/sign-in.",
            };
            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operation, context, _) =>
        {
            if (!context.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(JwtBearerDefaults.AuthenticationScheme, context.Document)] = [],
                    },
                ];
            }

            if (context.Description.ActionDescriptor.EndpointMetadata.OfType<SafeToRetryAttribute>().Any())
            {
                operation.Parameters ??= [];
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = SafeToRetryAttribute.Header,
                    In = ParameterLocation.Header,
                    Description = "A new UUID for each payment or other action. If the connection drops, send the same request again with the same one: it is never done twice.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = SafeToRetryAttribute.MaxKeyLength },
                });
            }

            return Task.CompletedTask;
        });
    });
}

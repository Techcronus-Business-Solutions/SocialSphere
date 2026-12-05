using Microsoft.OpenApi;

namespace SocialSphere.Api.Infrastructure;

/// <summary>
/// Swagger UI setup with an "Authorize" button: call POST /api/auth/demo (or /login), copy the token, click
/// Authorize and paste it. Kept in its own file because it is the only code that touches the OpenAPI model types.
/// </summary>
public static class SwaggerSetup
{
    public static IServiceCollection AddSwaggerWithBearer(this IServiceCollection services)
    {
        services.AddSwaggerGen(o =>
        {
            o.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Sign in with POST /api/auth/demo, then paste the returned token here."
            });
            o.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("bearer", document)] = []
            });
        });
        return services;
    }
}

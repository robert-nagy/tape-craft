using System.Text.Json;

namespace TapeCraft.Api.Web;

/// <summary>Error answers as problem details (RFC 9457), with the fields at fault and a code the page can read.</summary>
public static class BadRequestDetails
{
    public const string InvalidRequest = "invalid_request";

    public static IServiceCollection AddErrorResponses(this IServiceCollection services)
    {
        services.AddValidation();
        // In every environment, not only in development, so that UseBadRequestDetails can answer.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            if (context.ProblemDetails is not HttpValidationProblemDetails invalid) return;

            // Validation names C# properties; the caller knows the JSON fields.
            invalid.Errors = invalid.Errors.ToDictionary(error => JsonNamingPolicy.CamelCase.ConvertName(error.Key), error => error.Value);
            invalid.Extensions["code"] = InvalidRequest;
        });

        return services;
    }

    /// <summary>Says which field of a body could not be read. Register it before the endpoints.</summary>
    public static IApplicationBuilder UseBadRequestDetails(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        try
        {
            await next(context);
        }
        catch (BadHttpRequestException failure) when (!context.Response.HasStarted)
        {
            await Answer(failure).ExecuteAsync(context);
        }
    });

    private static IResult Answer(BadHttpRequestException failure)
    {
        if (failure.StatusCode != StatusCodes.Status400BadRequest)
            return Problems.Create(failure.StatusCode, InvalidRequest, "The request could not be read.");

        // The path leads to the field, as in "$.revision"; "$" is the body itself. The parser's own message stays here.
        var field = (failure.InnerException as JsonException)?.Path?.TrimStart('$').TrimStart('.');
        var errors = string.IsNullOrEmpty(field)
            ? new Dictionary<string, string[]> { ["body"] = ["The body must be a JSON object."] }
            : new Dictionary<string, string[]> { [field] = ["This field is unknown or its value has the wrong type."] };

        return Results.ValidationProblem(errors);
    }
}

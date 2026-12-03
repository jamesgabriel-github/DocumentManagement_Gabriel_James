using Microsoft.AspNetCore.Mvc.Filters;

namespace DocsManagement.Api.Errors;

/// <summary>
/// Reads the form before model binding does. Model binding turns Kestrel's "request body too large"
/// exception into a 400; reading here lets it reach <see cref="GlobalExceptionHandler"/> as a 413.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ReportOversizedFormAttribute : Attribute, IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (request.HasFormContentType)
        {
            try
            {
                await request.ReadFormAsync(context.HttpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException
                && ex is not BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
            {
                // A malformed form: model binding hits the same error and answers 400.
            }
        }

        await next();
    }
}

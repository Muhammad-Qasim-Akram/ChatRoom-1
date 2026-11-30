using ChatRoom.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace ChatRoom.Api.Middleware;

// Translates our exceptions into the JSON shapes the frontend/DRF clients expect.
// (Django handled this inside DRF's exception handler; in ASP.NET we do it in the
//  middleware pipeline.)
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    public ExceptionHandlingMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (ValidationException ex)
        {
            // DRF-style field errors: { "field": ["msg", ...] }
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(ex.Errors);
        }
        catch (UnauthorizedException ex)
        {
            // SimpleJWT-style: { "detail": "..." } with 401.
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { detail = ex.Message });
        }
        catch (ApiErrorException ex)
        {
            // Django view-style: { "error": "..." } with the view's status code.
            context.Response.StatusCode = ex.StatusCode;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { error = ex.Error });
        }
        // Anything else bubbles to UseExceptionHandler (500) registered in Program.cs.
    }
}
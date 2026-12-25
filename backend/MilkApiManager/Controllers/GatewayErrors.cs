using System.Net;
using Microsoft.AspNetCore.Mvc;
using MilkApiManager.Models;
using MilkApiManager.Services;

namespace MilkApiManager.Controllers;

internal static class GatewayErrors
{
    /// <summary>Maps a failed gateway change to a response, or null when the exception is something else.</summary>
    public static ObjectResult? ToResult(Exception ex) => ex switch
    {
        GatewayValidationException => Result(400, "ValidationError", ex.Message),
        GatewayConflictException => new ConflictObjectResult(new ApiError("Conflict", ex.Message)),
        HttpRequestException { StatusCode: HttpStatusCode.BadRequest } => Result(400, "GatewayRejected", ex.Message),
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => Result(404, "NotFound", ex.Message),
        HttpRequestException => Result(502, "GatewayError", "APISIX did not confirm the change; nothing was saved."),
        _ => null
    };

    private static ObjectResult Result(int status, string code, string message) =>
        new(new ApiError(code, message)) { StatusCode = status };
}

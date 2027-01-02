using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Data.Clients;

namespace Zelvo.Api.Conventions;

/// <summary>
/// Task T1: a choice the client partition refuses is the caller's mistake, not a server error: a
/// group or person who does not serve the ticket's client (422 <c>not-serving-client</c>), or a
/// change of a client the caller does not work for that only the database noticed (404, never data).
/// </summary>
internal sealed class ClientExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        switch (exception)
        {
            case NotServingClientException:
                await ApiProblem.WriteAsync(httpContext, StatusCodes.Status422UnprocessableEntity, "not-serving-client",
                    "The group or person does not serve this client. Give them access under Client access first, or choose another.").ConfigureAwait(false);
                return true;
            case DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.InsufficientPrivilege } }
                or PostgresException { SqlState: PostgresErrorCodes.InsufficientPrivilege }:
                await ApiProblem.WriteAsync(httpContext, StatusCodes.Status404NotFound, "client-not-found", "This record belongs to a client you do not serve.").ConfigureAwait(false);
                return true;
            default:
                return false;
        }
    }
}

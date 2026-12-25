using System;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Alcatraz.Context;
using Microsoft.AspNetCore.Http;

namespace Alcatraz.GameServices.Companion
{
    // The app connects to the bare server address and only listens; what it sends goes to CompanionInboxController.
    public class CompanionSocketMiddleware(RequestDelegate next)
    {
        public async Task InvokeAsync(HttpContext context, MainDbContext dbContext)
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                await next(context);
                return;
            }

            var profileId = await CompanionAuth.GetProfileIdAsync(dbContext, context.Request.Headers.Authorization);
            if (profileId == null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var connection = CompanionConnections.AddPhone(profileId, context.Request.Headers["Ubi-AppId"], socket);
            try
            {
                var buffer = new byte[4096];
                while (socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buffer, context.RequestAborted);
                    if (result.MessageType == WebSocketMessageType.Close)
                        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
            {
            }
            finally
            {
                CompanionConnections.Remove(connection);
            }
        }
    }
}

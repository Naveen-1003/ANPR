using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace NoPlate.Api.Hubs;

/// <summary>
/// Live push channel. The server broadcasts small notifications; the browser then re-fetches the data it shows.
/// Events: "scan" (a capture was processed), "unclearChanged", "insideChanged".
/// </summary>
[Authorize]
public class LiveHub : Hub { }

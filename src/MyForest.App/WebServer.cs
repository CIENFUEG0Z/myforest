using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyForest.Core;
using MyForest.Core.Blocking;
using QRCoder;

namespace MyForest.App;

/// Servidor HTTP de la red local: sirve la interfaz (`wwwroot/`) y la API de `docs/api.md` al PC
/// (WebView2) y al celular. Escucha en todas las interfaces; el firewall (configurar.ps1) lo limita
/// a la subred local y cada pedido a `/api` exige el token de emparejamiento.
public static class WebServer
{
    public static WebApplication Build(ForestService forest, AppConfig config, EnforcementStatus status, Action showWindow)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot"),
        });
        builder.WebHost.UseUrls($"http://0.0.0.0:{config.Puerto}");
        builder.Logging.ClearProviders();
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            Json.Configure(o.SerializerOptions);
            o.SerializerOptions.WriteIndented = false;
            o.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never;
        });

        var app = builder.Build();
        var token = Encoding.UTF8.GetBytes(config.Token);

        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                var given = ctx.Request.Headers["X-MyForest-Token"].FirstOrDefault() ?? ctx.Request.Query["t"].FirstOrDefault() ?? "";
                if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), token))
                {
                    ctx.Response.StatusCode = 401;
                    await ctx.Response.WriteAsJsonAsync(new { error = "Falta el token: escanea el QR desde la app del PC." });
                    return;
                }
            }
            try
            {
                await next();
            }
            catch (ServiceError ex)
            {
                ctx.Response.StatusCode = ex.Status;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    error = ex.Message,
                    requiereConfirmacion = ctx.Request.Path == "/api/foco/cancelar" && ex.Status == 409,
                });
            }
            catch (BadHttpRequestException)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "Pedido mal formado." });
            }
        });
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            await next();
        });
        app.UseDefaultFiles();
        app.UseStaticFiles();

        DateTime Now() => DateTime.UtcNow;
        IResult State() => Results.Json(forest.State(Now(), status));
        IResult Data() => Results.Json(forest.Data());

        app.MapGet("/api/estado", State);
        app.MapGet("/api/datos", Data);

        app.MapPost("/api/foco/iniciar", (StartRequest r) => { forest.Start(r, Now()); return State(); });
        app.MapPost("/api/foco/cancelar", () => { forest.Cancel(); return State(); });
        app.MapPost("/api/foco/rendirse", () => { forest.GiveUp(Now()); return State(); });
        app.MapPost("/api/foco/terminar", () => { forest.FinishStopwatch(Now()); return State(); });
        app.MapPost("/api/foco/alternar", () => { forest.ToggleWorkRest(); return State(); });
        app.MapPost("/api/descanso/iniciar", (BreakRequest r) => { forest.StartBreak(r.Minutos, Now()); return State(); });
        app.MapPost("/api/descanso/terminar", () => { forest.FinishBreak(); return State(); });
        app.MapPost("/api/sesiones/{id:guid}/nota", (Guid id, NoteRequest r) => { forest.SetNote(id, r.Nota); return State(); });

        app.MapPost("/api/tareas", (TaskRequest r) => { forest.AddTask(r); return Data(); });
        app.MapPut("/api/tareas/{id:guid}", (Guid id, TaskRequest r) => { forest.UpdateTask(id, r); return Data(); });
        app.MapDelete("/api/tareas/{id:guid}", (Guid id) => { forest.DeleteTask(id); return Data(); });

        app.MapPost("/api/todos", (TodoRequest r) => { forest.AddTodo(r, Now()); return Data(); });
        app.MapPut("/api/todos/{id:guid}", (Guid id, TodoRequest r) => { forest.UpdateTodo(id, r); return Data(); });
        app.MapPost("/api/todos/{id:guid}/alternar", (Guid id) => { forest.ToggleTodo(id, Now()); return Data(); });
        app.MapDelete("/api/todos/{id:guid}", (Guid id) => { forest.DeleteTodo(id); return Data(); });
        app.MapPost("/api/todos/limpiar-completados", () => { forest.ClearCompletedTodos(); return Data(); });

        app.MapGet("/api/bloqueo/reglas", () => Results.Json(forest.GetRules()));
        app.MapPut("/api/bloqueo/reglas", (BlockConfig c) => { forest.SetRules(c); return Results.Json(forest.GetRules()); });
        app.MapPost("/api/bloqueo/pases", (PassRequest r) => { forest.RequestPass(r, Now()); return State(); });
        app.MapPost("/api/bloqueo/pases/{id:guid}/confirmar", (Guid id) => { forest.ConfirmPass(id, Now()); return State(); });

        app.MapPost("/api/ventana/mostrar", () => { showWindow(); return Results.NoContent(); });

        app.MapGet("/api/conexion", () =>
        {
            var ips = Network.LanAddresses();
            var url = PhoneUrl(ips.FirstOrDefault() ?? "127.0.0.1", config);
            var tsIp = Network.TailscaleAddress();
            var tsUrl = tsIp is null ? null : PhoneUrl(tsIp, config);
            return Results.Json(new
            {
                urlCelular = url, qrSvg = Qr(url), ips, puerto = config.Puerto, dnsActivo = status.DnsOk,
                tailscale = tsIp is null ? null : new { ip = tsIp, url = tsUrl, qrSvg = Qr(tsUrl!) },
            });
        });

        return app;
    }

    static string PhoneUrl(string ip, AppConfig config) => $"http://{ip}:{config.Puerto}/?t={config.Token}";

    static string Qr(string text)
    {
        using var data = new QRCodeGenerator().CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(6);
    }
}

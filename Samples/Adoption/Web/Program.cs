using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using FileManager;
using FileManager.AspNetCore;
using FileManager.Persistence;
using FileManager.Persistence.Relational;
using FileManager.Persistence.Sqlite;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--verify").ToArray());
var database = Environment.GetEnvironmentVariable("FM_DATABASE") ?? "Data Source=web.sqlite";
builder.Services.AddScoped(_ => new SqliteConnection(database));
builder.Services.AddFileManager(files =>
{
    AdoptionScenario.Configure(files);
    files.UseSqlite(services => services.GetRequiredService<SqliteConnection>());
});
builder.Services.AddControllers().AddFileManagerHttp<SampleActor>();
builder.Services.AddAuthentication("sample").AddScheme<AuthenticationSchemeOptions, SampleAuth>("sample", _ => { });
builder.Services.AddAuthorization();

await using var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>().MigrateAsync();
    if (args.Contains("--verify"))
    {
        var services = scope.ServiceProvider;
        var id = await AdoptionScenario.RunAsync(services);
        var connection = services.GetRequiredService<SqliteConnection>();
        await connection.OpenAsync();
        await using (var setup = connection.CreateCommand())
        {
            setup.CommandText = "CREATE TABLE IF NOT EXISTS demo_record (id TEXT PRIMARY KEY)";
            await setup.ExecuteNonQueryAsync();
        }

        await using var transaction = await connection.BeginTransactionAsync();
        await using var record = connection.CreateCommand();
        record.Transaction = (SqliteTransaction)transaction;
        record.CommandText = "INSERT INTO demo_record (id) VALUES (@id)";
        record.Parameters.AddWithValue("@id", id.ToString("N"));
        await record.ExecuteNonQueryAsync();
        var staged = services.GetRequiredService<IRelationalMetadataStore>().Enlist(transaction);
        var sdk = services.GetRequiredService<IFileManager>();
        await sdk.References.AttachAsync(staged, AdoptionScenario.Actor, id,
            new HostReference("record", id.ToString("N"), "attachment"));
        await transaction.CommitAsync();
        var committed = await services.GetRequiredService<IMetadataStore>().FindAsync(id);
        if (committed?.References.Length != 1)
            throw new InvalidOperationException("The record attachment did not commit.");

        return;
    }
}

await app.RunAsync();

internal sealed class SampleActor : IFileHttpActor
{
    public Task<FileActor> ResolveAsync(HttpContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new FileActor(context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
            context.User.FindFirstValue("owner") ?? ""));
    }
}

internal sealed class SampleAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var configured = Environment.GetEnvironmentVariable("FM_SAMPLE_TOKEN");
        var supplied = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(configured) || !supplied.StartsWith("Bearer ", StringComparison.Ordinal) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(configured), Encoding.UTF8.GetBytes(supplied[7..])))
            return Task.FromResult(AuthenticateResult.NoResult());

        var actor = AdoptionScenario.Actor;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor.Subject), new Claim("owner", actor.OwnerScope)],
            Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
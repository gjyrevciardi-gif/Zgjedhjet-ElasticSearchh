using Microsoft.EntityFrameworkCore;
using APIzgjedhjet.Data;
using System.Text.Json.Serialization;
using Elasticsearch.Net;
using Nest;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// ── JSON: serialize enums as strings ──────────────────────────────────────────
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

// ── SQL Server (Entity Framework Core) ───────────────────────────────────────
builder.Services.AddDbContext<LifeDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        sqlOptions => sqlOptions.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null)
    )
);


// ── Elasticsearch (NEST) ──────────────────────────────────────────────────────
// Connection URI is read from appsettings; falls back to localhost:9200.
var esUri = builder.Configuration["Elasticsearch:Uri"] ?? "http://localhost:9200";
var esSettings = new ConnectionSettings(new Uri(esUri))
    .DefaultIndex("zgjedhjet")
    .EnableDebugMode()
    .PrettyJson();

builder.Services.AddSingleton<IElasticClient>(new ElasticClient(esSettings));

// ── Redis (StackExchange.Redis) ───────────────────────────────────────────────
// Connection string read from appsettings; falls back to localhost.
var redisConn = builder.Configuration["Redis:ConnectionString"] ?? "localhost:6379";
builder.Services.AddSingleton<IConnectionMultiplexer>(
    ConnectionMultiplexer.Connect(redisConn)
);

// ── Swagger / OpenAPI ─────────────────────────────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.MapControllers();


app.MapGet("/debug/table-info", async (LifeDbContext db) =>
{
    var canConnect = await db.Database.CanConnectAsync();
    var dbName = db.Database.GetDbConnection().Database;
    bool tableExists = false;
    long rowCount = 0;

    try
    {
        
        tableExists = await db.Zgjedhjet.AnyAsync() || true;
    }
    catch { tableExists = false; }

    if (tableExists)
    {
        try { rowCount = await db.Zgjedhjet.LongCountAsync(); }
        catch { rowCount = -1; }
    }

    return Results.Json(new { canConnect, database = dbName, tableExists, rowCount });
});

app.Run();
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Panda.Services;

var builder = WebApplication.CreateBuilder(args);

var dataFolder = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda");

builder.Services
    .AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()))
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
        new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var protection = builder.Services.AddDataProtection()
    .SetApplicationName("Panda")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataFolder, "keys")));
if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();

builder.Services.AddSingleton(new Database(dataFolder));
builder.Services.AddSingleton<ConnectionStore>();
builder.Services.AddSingleton<ConnectionStringFactory>();
builder.Services.AddSingleton<ConnectionTester>();
builder.Services.AddSingleton<SchemaReader>();
builder.Services.AddSingleton<DataComparer>();
builder.Services.AddSingleton<ComparisonStore>();
builder.Services.AddSingleton<CompareJob>();
builder.Services.AddSingleton<DataScriptWriter>();
builder.Services.AddSingleton<ScriptExporter>();

var app = builder.Build();

app.MapStaticAssets();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

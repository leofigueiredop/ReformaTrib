using Rnv.McpAgent;

var builder = Host.CreateApplicationBuilder(args);

// SCM launches services with cwd = C:\Windows\System32; anchor config to the install dir
// so appsettings.json next to the exe is found whether run as console or service.
builder.Environment.ContentRootPath = AppContext.BaseDirectory;

// Windows Service support
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "RNV-MCP-Agent";
});

builder.Services.Configure<AgentConfig>(builder.Configuration.GetSection("Agent"));
builder.Services.AddSingleton<DbAdapter>();
builder.Services.AddSingleton<AgentWorker>();
builder.Services.AddHostedService<AgentWorker>();

var host = builder.Build();
host.Run();

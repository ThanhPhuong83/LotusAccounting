using ScarletSails.MachineGateway;

// Bộ thu số liệu máy (277). Chạy: dotnet ScarletSails.MachineGateway.dll, hoặc cài làm dịch vụ Windows (sc create) / systemd.
// Cấu hình: appsettings.json, ghi đè bằng biến môi trường Gateway__ErpUrl, Gateway__Token (mã bộ thu), Gateway__DataDir, Gateway__FlushSeconds.
var builder = Host.CreateApplicationBuilder(args);
builder.Services.Configure<GatewayOptions>(builder.Configuration.GetSection("Gateway"));
builder.Services.AddHostedService<Worker>();
builder.Services.AddWindowsService(o => o.ServiceName = "ScarletSails Machine Gateway");
builder.Services.AddSystemd();
builder.Build().Run();

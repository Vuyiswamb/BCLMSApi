using BCLMSApi.Data;
using BCLMSApi.Services;
using Microsoft.AspNetCore.Http.Features;

const long MaxPdfBytes = 10 * 1024 * 1024;
const long MultipartRequestBytes = MaxPdfBytes + 1 * 1024 * 1024;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = MultipartRequestBytes;
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = MultipartRequestBytes;
});
builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ExternalHomeAffairsAuthenticator>();
builder.Services.AddScoped<ExternalSystemClientService>();
builder.Services.AddSingleton<IEmailDeliveryQueue, EmailDeliveryQueue>();
builder.Services.AddHostedService(serviceProvider => (EmailDeliveryQueue)serviceProvider.GetRequiredService<IEmailDeliveryQueue>());
builder.Services.AddScoped<Datalayer>();
builder.Services.AddScoped<InvoiceRepository>();
builder.Services.AddHttpClient<BankMePaymentService>(client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<InvoiceItemRepository>();
builder.Services.AddScoped<ApplicationLookupRepository>();
builder.Services.AddScoped<EventPremiseRepository>();
builder.Services.AddScoped<DashboardRepository>();
builder.Services.AddScoped<CustomerAdministrationRepository>();
builder.Services.AddScoped<AuthDiagnosticsRepository>();
builder.Services.AddScoped<StallsRepository>();
builder.Services.AddScoped<PermitVerificationRepository>();
builder.Services.AddScoped<AssistedIntakeRepository>();
builder.Services.AddScoped<ReceptionVisitRepository>();
builder.Services.AddScoped<WorkflowTemplateRepository>();
builder.Services.AddScoped<AttachmentTypeRepository>();
builder.Services.AddScoped<WorkshopRepository>();
builder.Services.AddScoped<IAuthRepository, AuthRepository>();
builder.Services.AddScoped<IFormalBusinessRepository, FormalBusinessRepository>();
builder.Services.AddScoped<IComplaintRepository, ComplaintRepository>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IFormalBusinessService, FormalBusinessService>();
builder.Services.AddScoped<HomeAffairsLookupStore>();
builder.Services.AddScoped<ExternalHomeAffairsAuditStore>();
builder.Services.AddHttpClient<IHanisVerificationService, HanisVerificationService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<IComplaintService, ComplaintService>();
builder.Services.AddScoped<ComplaintConversationService>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddHostedService<OverdueEscalationHostedService>();
builder.Services.AddHttpClient<ISmsService, SmsService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.MaxResponseContentBufferSize = 64 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<ISystemSettingsService, SystemSettingsService>();
builder.Services.AddSingleton<IUserTokenService, UserTokenService>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("BclmsDevelopmentCors", policy =>
    {
        var allowedOrigins = builder.Configuration
            .GetSection("Portal:AllowedOrigins")
            .Get<string[]>()
       ?? ["http://localhost:4200", "http://localhost:4201", "http://ce19viis071/", "http://ce19viis071/BCLMS/", "https://TBC.tshwane.gov.za", "https://spazashopregister.tshwane.gov.za/"];


        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (app.Environment.IsProduction())
{
    app.UseHttpsRedirection();
}

app.UseCors("BclmsDevelopmentCors");

app.UseAuthorization();

app.MapControllers();

app.Run();


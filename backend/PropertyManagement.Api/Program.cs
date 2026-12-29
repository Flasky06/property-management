using System.Globalization;
using PropertyManagement.Controllers;
using PropertyManagement.Repositories.InMemory;
using PropertyManagement.Security;
using PropertyManagement.Services;

// Dates and amounts in emails and texts look the same whatever computer this runs on.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

if (!builder.Configuration.GetValue<bool>("UseInMemoryStorage"))
{
    throw new InvalidOperationException(
        "There is no database yet. Run in the Development environment, which sets UseInMemoryStorage.");
}

builder.Services.AddErrorResponses();
builder.Services.AddHealthChecks();
builder.Services.AddApiDocument();

builder.Services
    .AddControllers(options =>
    {
        JsonFormat.Apply(options.InputFormatters, options.OutputFormatters);
        options.Conventions.Add(new SuccessResponses());
        options.Filters.Add<OneChangeAtATime>();
    })
    .AddJsonOptions(options => JsonFormat.Apply(options.JsonSerializerOptions));

// The API description reads this one.
builder.Services.ConfigureHttpJsonOptions(options => JsonFormat.Apply(options.SerializerOptions));

builder.Services.AddSecurity(builder.Configuration, canGenerateKey: true);
builder.Services.AddSingleton(new InvitationSettings(
    builder.Configuration["WebAppUrl"] ?? throw new InvalidOperationException("Set WebAppUrl to the address of the web app.")));
builder.Services.AddInMemoryStorage();
builder.Services.AddBusinessServices();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    // Browsers that came once never try the unencrypted address again.
    app.UseHsts();
}

app.UseCorrelationId();
app.UseExceptionHandler();
app.Use((context, next) =>
{
    context.RequestServices.GetRequiredService<TrailActor>().Begin();
    return next(context);
});
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Property Management API");
        options.EnablePersistAuthorization();
    });
    app.MapOpenApi().AllowAnonymous();
    app.MapGet("/development/messages", (RecordedMessages messages) => messages.All)
        .WithTags("Development")
        .WithSummary("Read the emails and texts that would have been sent. Exists only in development")
        .AllowAnonymous();
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription().AllowAnonymous();
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();

await InMemorySetup.AddStartingDataAsync(app.Services, app.Configuration);

app.Run();

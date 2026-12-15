using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Hubs;
using StudyBuddy.Models;
using StudyBuddy.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddSignalR();
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<ChatMediaStore>();   // chat photo/video storage
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Home/Denied";   // logged in but not allowed (e.g. a student opening /Admin)
        o.ExpireTimeSpan = TimeSpan.FromDays(7);
        o.SlidingExpiration = true;

        // On every request, make sure the account still exists and its role still matches the cookie.
        // A deleted user is signed out, and a role change (or an old cookie without a role) forces a fresh login.
        o.Events.OnValidatePrincipal = async ctx =>
        {
            var role = ctx.Principal?.FindFirstValue(ClaimTypes.Role) ?? "";
            var ok = int.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id);
            if (ok)
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                ok = await db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.Role == role);
            }
            if (!ok)
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.GetMigrations().Any()) db.Database.Migrate();
    else db.Database.EnsureCreated();
    Seeder.Seed(db, scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>());
}

// ---- Global error handling (must be first in the pipeline) ----
app.UseExceptionHandler("/Home/Error");
app.UseStatusCodePagesWithReExecute("/Home/Error", "?statusCode={0}");

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapHub<ChatHub>("/chathub");
app.MapControllerRoute("default", "{controller=Groups}/{action=Index}/{id?}");
app.Run();
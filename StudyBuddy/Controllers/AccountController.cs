using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Models;
using StudyBuddy.Services;
namespace StudyBuddy.Controllers;

public class AccountController(AppDbContext db, IPasswordHasher<User> hasher,
                               ILogger<AccountController> logger, IWebHostEnvironment env, AvatarStore avatars) : Controller
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    Task<User?> CurrentUser() => db.Users.FindAsync(Uid).AsTask();

    
    [HttpGet] public IActionResult Register() => User.Identity?.IsAuthenticated == true ? RedirectToAction("Index", "Groups") : View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        var username = vm.Username;
        var email = vm.Email.Trim().ToLowerInvariant();

        if (await db.Users.AnyAsync(u => u.Username == username))
            ModelState.AddModelError(nameof(vm.Username), "This username is already taken. Please choose another.");
        if (await db.Users.AnyAsync(u => u.Email == email))
            ModelState.AddModelError(nameof(vm.Email), "This email is already registered.");
        if (!ModelState.IsValid) return View(vm);

        var user = new User { Name = vm.Name, Username = username, Email = email, Role = Roles.User };
        user.PasswordHash = hasher.HashPassword(user, vm.Password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            ModelState.AddModelError("", "That username or email was just taken. Please try different details.");
            return View(vm);
        }

        await SignInUser(user);
        TempData["Success"] = $"Welcome to StudyBuddy, {user.Name}!";
        return RedirectToAction("Index", "Groups");
    }

    [HttpGet] public IActionResult Login(string? returnUrl = null) { ViewBag.ReturnUrl = returnUrl; return View(); }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginVm vm, string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        if (!ModelState.IsValid) return View(vm);

        var username = vm.Username.Trim();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username);
        if (user == null || hasher.VerifyHashedPassword(user, user.PasswordHash, vm.Password) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError("", "Invalid username or password.");
            return View(vm);
        }
        if (user.IsSuspended)
        {
            ModelState.AddModelError("", "This account has been suspended. Please contact an administrator.");
            return View(vm);
        }
        await SignInUser(user);

        if (Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl!);
        return user.Role == Roles.Admin ? RedirectToAction("Index", "Admin") : RedirectToAction("Index", "Groups");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet] public IActionResult ForgotPassword() => View(new ForgotPasswordVm());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        var email = vm.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);

        string? link = null;
        if (user != null)
        {
            var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            user.ResetTokenHash = HashToken(token);
            user.ResetTokenExpires = DateTime.UtcNow.AddMinutes(30);
            await db.SaveChangesAsync();

            link = Url.Action(nameof(ResetPassword), "Account", new { token }, Request.Scheme);

            logger.LogWarning("PASSWORD RESET LINK for {Username} (valid 30 minutes): {Link}", user.Username, link);
        }

        ViewBag.DevLink = env.IsDevelopment() ? link : null;
        return View("ForgotPasswordSent");
    }

    [HttpGet]
    public async Task<IActionResult> ResetPassword(string? token)
    {
        if (await UserForToken(token) == null) ViewBag.Invalid = true;
        return View(new ResetPasswordVm { Token = token ?? "" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordVm vm)
    {
        var user = await UserForToken(vm.Token);
        if (user == null) { ViewBag.Invalid = true; return View(new ResetPasswordVm()); }
        if (!ModelState.IsValid) return View(vm);

        user.PasswordHash = hasher.HashPassword(user, vm.NewPassword);
        user.ResetTokenHash = null;
        user.ResetTokenExpires = null;
        await db.SaveChangesAsync();

        TempData["Success"] = "Your password was reset. Log in with your new password.";
        return RedirectToAction(nameof(Login));
    }

    [Authorize]
    public async Task<IActionResult> Profile()
    {
        var u = await CurrentUser();
        if (u == null) return await ForceLogout();
        ViewBag.Joined = await db.Members.CountAsync(m => m.UserId == u.Id && m.Status == MembershipStatus.Approved);
        ViewBag.Created = await db.Groups.CountAsync(g => g.CreatorId == u.Id);
        return View(u);
    }

    [Authorize, HttpGet]
    public async Task<IActionResult> EditProfile()
    {
        var u = await CurrentUser();
        if (u == null) return await ForceLogout();
        ViewBag.Email = u.Email;
        ViewBag.MyId = u.Id;
        ViewBag.AvatarPath = u.AvatarPath;
        return View(new ProfileVm { Name = u.Name, Bio = u.Bio });
    }

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditProfile(ProfileVm vm, IFormFile? avatar, bool removeAvatar)
    {
        var u = await CurrentUser();
        if (u == null) return await ForceLogout();
        ViewBag.Email = u.Email;
        ViewBag.MyId = u.Id;
        ViewBag.AvatarPath = u.AvatarPath;
        if (!ModelState.IsValid) return View(vm);

        string? newAvatar = null;
        if (avatar != null && avatar.Length > 0)
        {
            var (saved, error) = await avatars.SaveAsync(avatar);
            if (saved == null)
            {
                ModelState.AddModelError("avatar", error!);
                return View(vm);
            }
            newAvatar = saved;
        }

        var oldAvatar = u.AvatarPath;
        u.Name = vm.Name;
        u.Bio = vm.Bio;
        if (newAvatar != null) u.AvatarPath = newAvatar;
        else if (removeAvatar) u.AvatarPath = null;
        await db.SaveChangesAsync();
        if (oldAvatar != u.AvatarPath) avatars.Delete(oldAvatar);
        await SignInUser(u);
        TempData["Success"] = "Your profile was updated.";
        return RedirectToAction(nameof(Profile));
    }

    [Authorize, HttpGet]
    public async Task<IActionResult> Avatar(int id, string? v = null)
    {
        var file = await db.Users.AsNoTracking().Where(x => x.Id == id).Select(x => x.AvatarPath).FirstOrDefaultAsync();
        if (string.IsNullOrEmpty(file)) return NotFound();

        var path = avatars.PathFor(file);
        if (!System.IO.File.Exists(path)) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=86400";
        return PhysicalFile(path, avatars.ContentTypeFor(file));
    }

    [Authorize, HttpGet] public IActionResult ChangePassword() => View(new ChangePasswordVm());

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordVm vm)
    {
        var u = await CurrentUser();
        if (u == null) return await ForceLogout();
        if (!ModelState.IsValid) return View(vm);

        if (hasher.VerifyHashedPassword(u, u.PasswordHash, vm.CurrentPassword) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError(nameof(vm.CurrentPassword), "Current password is incorrect.");
            return View(vm);
        }
        if (vm.NewPassword == vm.CurrentPassword)
        {
            ModelState.AddModelError(nameof(vm.NewPassword), "New password must be different from the current one.");
            return View(vm);
        }

        u.PasswordHash = hasher.HashPassword(u, vm.NewPassword);
        await db.SaveChangesAsync();
        await SignInUser(u);
        TempData["Success"] = "Your password was changed.";
        return RedirectToAction(nameof(Profile));
    }

    static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    Task<User?> UserForToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return Task.FromResult<User?>(null);
        var hash = HashToken(token.Trim());
        var now = DateTime.UtcNow;
        return db.Users.FirstOrDefaultAsync(u => u.ResetTokenHash == hash && u.ResetTokenExpires > now);
    }

    async Task<IActionResult> ForceLogout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Error"] = "Please log in again.";
        return RedirectToAction(nameof(Login));
    }

    Task SignInUser(User u)
    {
        var id = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new Claim(ClaimTypes.Name, u.Name),
            new Claim(ClaimTypes.Email, u.Email),
            new Claim(ClaimTypes.Role, u.Role)
        }, CookieAuthenticationDefaults.AuthenticationScheme);
        return HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(id),
            new AuthenticationProperties { IsPersistent = true });
    }
}
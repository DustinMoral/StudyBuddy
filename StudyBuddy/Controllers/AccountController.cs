using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Models;
namespace StudyBuddy.Controllers;

public class AccountController(AppDbContext db, IPasswordHasher<User> hasher) : Controller
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    Task<User?> CurrentUser() => db.Users.FindAsync(Uid).AsTask();

    // ---------------- Register / Login / Logout ----------------
    [HttpGet] public IActionResult Register() => User.Identity?.IsAuthenticated == true ? RedirectToAction("Index", "Groups") : View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        var username = vm.Username;                      // stored exactly as typed (upper/lower case kept)
        var email = vm.Email.Trim().ToLowerInvariant();

        // The Username column uses a case-insensitive collation, so "Maria_S" and "maria_s" are the same username.
        if (await db.Users.AnyAsync(u => u.Username == username))
            ModelState.AddModelError(nameof(vm.Username), "This username is already taken. Please choose another.");
        if (await db.Users.AnyAsync(u => u.Email == email))
            ModelState.AddModelError(nameof(vm.Email), "This email is already registered.");
        if (!ModelState.IsValid) return View(vm);

        // Everyone who registers is a regular student. Admins can only be created directly in the database.
        var user = new User { Name = vm.Name, Username = username, Email = email, Role = Roles.User };
        user.PasswordHash = hasher.HashPassword(user, vm.Password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)   // two people registering the same username/email at the same moment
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

        var username = vm.Username.Trim();               // case-insensitive match via the column collation
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username);
        if (user == null || hasher.VerifyHashedPassword(user, user.PasswordHash, vm.Password) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError("", "Invalid username or password.");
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

    // ---------------- Profile ----------------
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
        return View(new ProfileVm { Name = u.Name, Bio = u.Bio });
    }

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditProfile(ProfileVm vm)
    {
        var u = await CurrentUser();
        if (u == null) return await ForceLogout();
        ViewBag.Email = u.Email;
        if (!ModelState.IsValid) return View(vm);

        u.Name = vm.Name;
        u.Bio = vm.Bio;
        await db.SaveChangesAsync();
        await SignInUser(u);   // refresh the cookie so the navbar shows the new name
        TempData["Success"] = "Your profile was updated.";
        return RedirectToAction(nameof(Profile));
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

    // ---------------- Helpers ----------------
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
            new Claim(ClaimTypes.Role, u.Role)          // "User" or "Admin": drives [Authorize(Roles = "Admin")]
        }, CookieAuthenticationDefaults.AuthenticationScheme);
        return HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(id),
            new AuthenticationProperties { IsPersistent = true });
    }
}
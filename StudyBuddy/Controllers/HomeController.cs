using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using StudyBuddy.Models;
namespace StudyBuddy.Controllers;

[AllowAnonymous]
public class HomeController(ILogger<HomeController> logger, IWebHostEnvironment env) : Controller
{
    public IActionResult Index() => RedirectToAction("Index", "Groups");

    
    public IActionResult Denied() => Error(403);

    
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error(int? statusCode = null)
    {
        
        var feature = HttpContext.Features.Get<IExceptionHandlerPathFeature>();
        if (feature?.Error != null)
        {
            logger.LogError(feature.Error, "Unhandled exception while processing {Path}", feature.Path);
            statusCode = 500;
        }

        var code = statusCode is >= 400 and <= 599 ? statusCode.Value : 500;
        Response.StatusCode = code;

        var (title, message) = code switch
        {
            404 => ("Oops! Page Not Found",
                    "The page you're looking for doesn't exist, or it may have been moved or deleted."),
            400 => ("Bad Request",
                    "We couldn't understand that request. Please go back and try again."),
            401 or 403 => ("Access Denied",
                    "You don't have permission to view this page."),
            >= 500 => ("Something went wrong on our end",
                    "An unexpected error occurred. It's not your fault. Please try again in a moment."),
            _ => ("Something went wrong",
                    "We couldn't complete that request. Please try again.")
        };

        return View("Error", new ErrorViewModel
        {
            StatusCode = code,
            Title = title,
            Message = message,
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
        });
    }

    
    public IActionResult Crash()
    {
        if (!env.IsDevelopment()) return NotFound();
        throw new InvalidOperationException("Test exception from /Home/Crash");
    }
}
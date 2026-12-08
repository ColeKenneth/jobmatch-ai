using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;
public class PrivacyController : Controller
{
    [HttpGet("/privacy")]
    public IActionResult Index(){ViewData["Title"]="Privacy and security";return View();}
}

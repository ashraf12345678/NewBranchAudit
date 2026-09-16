using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

public class HomeController : Controller
{
    [HttpGet]
    public IActionResult Index() => View();
}

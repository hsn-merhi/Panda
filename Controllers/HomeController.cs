using Microsoft.AspNetCore.Mvc;

namespace Panda.Controllers;

public class HomeController : Controller
{
    public IActionResult Index() => View();
}

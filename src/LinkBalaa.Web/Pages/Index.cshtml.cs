using LinkBalaa.Web.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;

namespace LinkBalaa.Web.Pages;

public class IndexModel : PageModel
{
    private readonly LinkChecker _checker;
    private readonly IMemoryCache _cache;

    public IndexModel(LinkChecker checker, IMemoryCache cache)
    {
        _checker = checker;
        _cache = cache;
    }

    [BindProperty]
    public string? Link { get; set; }

    public CheckResult? Result { get; private set; }

    public void OnGet(string? id)
    {
        if (id is null)
        {
            return;
        }

        if (_cache.TryGetValue("check:" + id, out CheckResult? result) && result is not null)
        {
            Result = result;
            _cache.Remove("check:" + id);
        }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Link))
        {
            ModelState.AddModelError(string.Empty, "ލިންކް އެއް ލައްވާ.");
            return Page();
        }

        var result = await _checker.CheckAsync(Link, cancellationToken);

        if (result.Reason == Reasons.InvalidUrl)
        {
            ModelState.AddModelError(string.Empty, "މިއީ ރަނގަޅު ލިންކެއް ނޫން.");
            return Page();
        }

        var id = Guid.NewGuid().ToString("N");
        _cache.Set("check:" + id, result, TimeSpan.FromMinutes(5));

        return RedirectToPage(new { id });
    }
}

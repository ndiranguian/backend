using DrinkApp.Api.Dtos;
using DrinkApp.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DrinkApp.Api.Controllers.Admin;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = "StaffOrAdmin")]
public class AdminProductsController : ControllerBase
{
    private readonly CatalogService _catalog;
    public AdminProductsController(CatalogService catalog) => _catalog = catalog;

    [HttpGet("products")]
    public Task<List<AdminProductDto>> List() => _catalog.AdminProductsAsync();

    [HttpPost("products")]
    public async Task<IActionResult> Create([FromBody] ProductInput input) => StatusCode(201, await _catalog.CreateProductAsync(input));

    [HttpPut("products/{id:int}")]
    public Task<AdminProductDto> Update(int id, [FromBody] ProductInput input) => _catalog.UpdateProductAsync(id, input);

    [HttpPost("products/{id:int}/stock")]
    public Task<AdminProductDto> Stock(int id, [FromBody] StockBody body) => _catalog.AdjustStockAsync(id, body.Delta, body.Set);

    [HttpPost("products/{id:int}/image")]
    [RequestSizeLimit(1_000_000)]
    public Task<AdminProductDto> UploadImage(int id, [FromBody] ImageBody body) => _catalog.SetImageAsync(id, body.DataUrl);

    [HttpDelete("products/{id:int}/image")]
    public Task<AdminProductDto> RemoveImage(int id) => _catalog.RemoveImageAsync(id);

    [HttpDelete("products/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Delete(int id) =>
        await _catalog.DeleteProductAsync(id) ? NoContent() : Ok(new { deactivated = true });

    [HttpPost("categories")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> CreateCategory([FromBody] CategoryInput input) => StatusCode(201, await _catalog.CreateCategoryAsync(input.Name));

    [HttpPut("categories/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    public Task<CategoryDto> UpdateCategory(int id, [FromBody] CategoryInput input) => _catalog.UpdateCategoryAsync(id, input);
}

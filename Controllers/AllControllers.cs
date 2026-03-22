using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WanderSmart.API.DTOs;
//using WanderSmart.API.DTOs.WanderSmart.API.DTOs.WanderSmart.API.DTOs.WanderSmart.API.DTOs.WanderSmart.API.DTOs;
using WanderSmart.API.Services;
using WanderSmart.Core.Entities;
using WanderSmart.Infrastructure.Data;

// ============================================================
// AuthController
// ============================================================
namespace WanderSmart.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController(IAuthService authService) : ControllerBase
{
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req)
    {
        try { return Ok(new ApiResponse<AuthResponse>(true, "Registration successful", await authService.RegisterAsync(req))); }
        catch (InvalidOperationException ex) { return Conflict(new ApiError(ex.Message)); }
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        try { return Ok(new ApiResponse<AuthResponse>(true, "Login successful", await authService.LoginAsync(req))); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new ApiError(ex.Message)); }
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest req)
    {
        try { return Ok(new ApiResponse<AuthResponse>(true, null, await authService.RefreshTokenAsync(req.RefreshToken))); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new ApiError(ex.Message)); }
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout([FromBody] RefreshTokenRequest req)
    {
        await authService.RevokeTokenAsync(req.RefreshToken);
        return Ok(new ApiResponse<object>(true, "Logged out", null));
    }
}

// ============================================================
// DestinationsController
// ============================================================
[ApiController]
[Route("api/[controller]")]
public class DestinationsController(WanderSmartDbContext db) : ControllerBase
{
    [HttpGet("categories")]
    public async Task<IActionResult> GetCategories()
    {
        var cats = await db.DestinationCategories
            .Select(c => new DestinationCategoryDto(c.Id, c.Name, c.Icon, c.Description, c.ColorHex,
                c.Destinations.Count(d => d.IsActive)))
            .ToListAsync();
        return Ok(new ApiResponse<List<DestinationCategoryDto>>(true, null, cats));
    }

    [HttpGet]
    public async Task<IActionResult> GetDestinations(
        [FromQuery] int? categoryId,
        [FromQuery] string? search,
        [FromQuery] string? state,
        [FromQuery] int page = 1,
         int pageSize = 12)
    {
        var query = db.Destinations.Include(d => d.Category)
            .Include(d => d.Attractions)
            .Where(d => d.IsActive);

        if (categoryId.HasValue) query = query.Where(d => d.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(d => d.Name.Contains(search) || d.State.Contains(search) || (d.Tags != null && d.Tags.Contains(search)));
        if (!string.IsNullOrWhiteSpace(state)) query = query.Where(d => d.State == state);

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(d => d.AvgRating)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(d => new DestinationListDto(
                d.Id, d.Name, d.State, d.Country,
                d.Category.Name, d.Category.Icon, d.Category.ColorHex,
                d.Description, d.AvgRating, d.ImageUrl, d.Tags,
                $"Best: Month {d.BestMonthsStart} – {d.BestMonthsEnd}",
                d.Attractions.Count
            )).ToListAsync();

        var result = new PagedResult<DestinationListDto>(items, total, page, pageSize,
            (int)Math.Ceiling(total / (double)pageSize));
        return Ok(new ApiResponse<PagedResult<DestinationListDto>>(true, null, result));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetDestination(int id)
    {
        var d = await db.Destinations
            .Include(x => x.Category)
            .Include(x => x.Attractions)
            .Include(x => x.Hotels).ThenInclude(h => h.BudgetTier)
            .Include(x => x.Restaurants).ThenInclude(r => r.BudgetTier)
            .Include(x => x.Reviews).ThenInclude(r => r.User)
            .FirstOrDefaultAsync(x => x.Id == id && x.IsActive);

        if (d == null) return NotFound(new ApiError("Destination not found"));

        var hotelPrices = d.Hotels.Select(h => h.PricePerNight).ToList();
        var mealCosts = d.Restaurants.Select(r => r.AvgMealCost).ToList();
        var entryFees = d.Attractions.Sum(a => a.EntryFee);

        var minPerDay = (hotelPrices.Any() ? hotelPrices.Min() : 0) + (mealCosts.Any() ? mealCosts.Min() * 3 : 0) + entryFees / (d.Attractions.Count > 0 ? d.Attractions.Count : 1);
        var maxPerDay = (hotelPrices.Any() ? hotelPrices.Max() : 0) + (mealCosts.Any() ? mealCosts.Max() * 3 : 0) + entryFees;

        var dto = new DestinationDetailDto(
            d.Id, d.Name, d.State, d.Country,
            new DestinationCategoryDto(d.Category.Id, d.Category.Name, d.Category.Icon, d.Category.Description, d.Category.ColorHex, 0),
            d.Description, d.AvgRating, d.ImageUrl,
            d.Tags?.Split(',', StringSplitOptions.TrimEntries) ?? [],
            $"Month {d.BestMonthsStart} to Month {d.BestMonthsEnd}",
            d.Attractions.Select(a => new AttractionDto(a.Id, a.Name, a.Type, a.EntryFee, a.DurationHours, a.Description,
                a.OpenTime?.ToString("HH:mm"), a.CloseTime?.ToString("HH:mm"), a.IsMustVisit)).ToList(),
            d.Hotels.Select(h => new HotelDto(h.Id, h.Name, h.BudgetTier.Name, h.PricePerNight, h.Rating, h.Address, h.Amenities)).ToList(),
            d.Restaurants.Select(r => new RestaurantDto(r.Id, r.Name, r.CuisineType, r.BudgetTier.Name, r.AvgMealCost, r.Rating, r.Specialty)).ToList(),
            d.Reviews.OrderByDescending(r => r.CreatedAt).Take(5)
                .Select(r => new ReviewDto(r.Id, $"{r.User.FirstName} {r.User.LastName[0]}.", r.Rating, r.ReviewText, r.CreatedAt)).ToList(),
            new BudgetEstimateDto(Math.Round(minPerDay, 2), Math.Round(maxPerDay, 2), Math.Round((minPerDay + maxPerDay) / 2, 2))
        );
        return Ok(new ApiResponse<DestinationDetailDto>(true, null, dto));
    }
}

// ============================================================
// TripPlansController
// ============================================================
[Authorize]
[ApiController]
[Route("api/[controller]")]
public class TripPlansController(ITripPlannerService plannerService) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? User.FindFirstValue("sub") ?? throw new Exception("User not found"));

    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] GeneratePlanRequest req)
    {
        try { return Ok(new ApiResponse<GeneratedPlanDto>(true, null, await plannerService.GeneratePlanAsync(req))); }
        catch (KeyNotFoundException ex) { return NotFound(new ApiError(ex.Message)); }
    }

    [HttpPost("save")]
    public async Task<IActionResult> SavePlan([FromBody] SavePlanRequest req)
    {
        var plan = await plannerService.SaveGeneratedPlanAsync(CurrentUserId, req.TripRequest, req.GeneratedPlan);
        return CreatedAtAction(nameof(GetPlan), new { id = plan.Id },
            new ApiResponse<TripPlanDetailDto>(true, "Trip plan saved", plan));
    }

    [HttpGet]
    public async Task<IActionResult> GetMyTrips()
    {
        var trips = await plannerService.GetUserTripsAsync(CurrentUserId);
        return Ok(new ApiResponse<List<TripPlanSummaryDto>>(true, null, trips));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetPlan(int id)
    {
        var plan = await plannerService.GetTripPlanAsync(id, CurrentUserId);
        if (plan == null) return NotFound(new ApiError("Trip plan not found"));
        return Ok(new ApiResponse<TripPlanDetailDto>(true, null, plan));
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeletePlan(int id)
    {
        var deleted = await plannerService.DeleteTripPlanAsync(id, CurrentUserId);
        if (!deleted) return NotFound(new ApiError("Trip plan not found"));
        return Ok(new ApiResponse<object>(true, "Trip deleted", null));
    }
}

// Save plan request wrapper
public record SavePlanRequest(CreateTripPlanRequest TripRequest, GeneratedPlanDto GeneratedPlan);

// ============================================================
// LookupController
// ============================================================
[ApiController]
[Route("api/[controller]")]
public class LookupController(WanderSmartDbContext db) : ControllerBase
{
    [HttpGet("budget-tiers")]
    public async Task<IActionResult> GetBudgetTiers()
    {
        var tiers = await db.BudgetTiers
            .Select(b => new BudgetTierDto(b.Id, b.Name, b.MinPerDay, b.MaxPerDay, b.Description))
            .ToListAsync();
        return Ok(new ApiResponse<List<BudgetTierDto>>(true, null, tiers));
    }

    [HttpGet("travel-modes")]
    public async Task<IActionResult> GetTravelModes()
    {
        var modes = await db.TravelModes
            .Select(m => new TravelModeDto(m.Id, m.Name, m.CostPerKm, m.Icon))
            .ToListAsync();
        return Ok(new ApiResponse<List<TravelModeDto>>(true, null, modes));
    }
}

// ============================================================
// WishlistController
// ============================================================
[Authorize]
[ApiController]
[Route("api/[controller]")]
public class WishlistController(WanderSmartDbContext db) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? User.FindFirstValue("sub") ?? throw new Exception());

    [HttpGet]
    public async Task<IActionResult> GetWishlist()
    {
        var items = await db.UserWishlists.Include(w => w.Destination).ThenInclude(d => d.Category)
            .Where(w => w.UserId == CurrentUserId)
            .Select(w => new WishlistDto(w.Id, w.DestinationId, w.Destination.Name,
                w.Destination.State, w.Destination.Category.Icon, w.AddedAt))
            .ToListAsync();
        return Ok(new ApiResponse<List<WishlistDto>>(true, null, items));
    }

    [HttpPost("{destinationId}")]
    public async Task<IActionResult> AddToWishlist(int destinationId)
    {
        if (await db.UserWishlists.AnyAsync(w => w.UserId == CurrentUserId && w.DestinationId == destinationId))
            return Conflict(new ApiError("Already in wishlist"));
        db.UserWishlists.Add(new UserWishlist { UserId = CurrentUserId, DestinationId = destinationId, AddedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Added to wishlist", null));
    }

    [HttpDelete("{destinationId}")]
    public async Task<IActionResult> RemoveFromWishlist(int destinationId)
    {
        var item = await db.UserWishlists.FirstOrDefaultAsync(w => w.UserId == CurrentUserId && w.DestinationId == destinationId);
        if (item == null) return NotFound();
        db.UserWishlists.Remove(item);
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Removed from wishlist", null));
    }
}

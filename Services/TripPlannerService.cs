using Microsoft.EntityFrameworkCore;
using WanderSmart.API.DTOs;
using WanderSmart.Core.Entities;
using WanderSmart.Infrastructure.Data;

namespace WanderSmart.API.Services;

// ============================================================
// ITripPlannerService
// ============================================================
public interface ITripPlannerService
{
    Task<GeneratedPlanDto> GeneratePlanAsync(GeneratePlanRequest req);
    Task<TripPlanDetailDto?> GetTripPlanAsync(int id, Guid userId);
    Task<List<TripPlanSummaryDto>> GetUserTripsAsync(Guid userId);
    Task<TripPlanDetailDto> SaveGeneratedPlanAsync(Guid userId, CreateTripPlanRequest req, GeneratedPlanDto generated);
    Task<bool> DeleteTripPlanAsync(int id, Guid userId);
}

// ============================================================
// TripPlannerService — Core AI-rule-based itinerary generator
// ============================================================
public class TripPlannerService(WanderSmartDbContext db) : ITripPlannerService
{
    // ---- Generate Itinerary ----
    public async Task<GeneratedPlanDto> GeneratePlanAsync(GeneratePlanRequest req)
    {
        var destination = await db.Destinations
            .Include(d => d.Category)
            .Include(d => d.Attractions)
            .Include(d => d.Hotels.Where(h => h.BudgetTierId == req.BudgetTierId && h.IsActive))
            .Include(d => d.Restaurants.Where(r => r.BudgetTierId == req.BudgetTierId))
            .FirstOrDefaultAsync(d => d.Id == req.DestinationId)
            ?? throw new KeyNotFoundException("Destination not found");

        var budgetTier = await db.BudgetTiers.FindAsync(req.BudgetTierId)
            ?? throw new KeyNotFoundException("Budget tier not found");

        var travelMode = await db.TravelModes.FindAsync(req.TravelModeId)
            ?? throw new KeyNotFoundException("Travel mode not found");

        // Sort attractions: must-visit first, then by entry fee desc
        var attractions = destination.Attractions
            .OrderByDescending(a => a.IsMustVisit)
            .ThenBy(a => a.EntryFee)
            .ToList();

        var hotel = destination.Hotels.FirstOrDefault();
        var restaurants = destination.Restaurants.ToList();

        var days = new List<GeneratedDayDto>();
        var attractionQueue = new Queue<DestinationAttraction>(attractions);
        var totalAttractionCost = 0m;
        var totalFoodCost = 0m;
        var totalAccomCost = 0m;

        for (int day = 1; day <= req.NumberOfDays; day++)
        {
            var items = new List<GeneratedItemDto>();
            var dayBudget = 0m;
            var isFirstOrLast = day == 1 || day == req.NumberOfDays;

            // Morning: Check-in / Travel arrival on Day 1
            if (day == 1)
            {
                var travelCost = req.DistanceKm.HasValue
                    ? req.DistanceKm.Value * travelMode.CostPerKm * req.NumberOfPeople
                    : 0m;

                items.Add(new("08:00", "Travel",
                    $"Depart & arrive at {destination.Name}",
                    $"Travel via {travelMode.Name}" + (req.DistanceKm.HasValue ? $" ({req.DistanceKm} km)" : ""),
                    travelCost, 180));
                dayBudget += travelCost;

                if (hotel != null)
                {
                    items.Add(new("12:00", "Hotel",
                        $"Check-in: {hotel.Name}",
                        $"★ {hotel.Rating} | ₹{hotel.PricePerNight}/night",
                        hotel.PricePerNight * req.NumberOfPeople, 30));
                    dayBudget += hotel.PricePerNight * req.NumberOfPeople;
                    totalAccomCost += hotel.PricePerNight * req.NumberOfPeople;
                }
            }

            // Mid-day lunch
            var lunch = GetMeal(restaurants, "Lunch");
            items.Add(new(isFirstOrLast ? "13:00" : "12:30", "Meal",
                lunch.Name, $"{lunch.CuisineType} | ₹{lunch.Cost}/person",
                lunch.Cost * req.NumberOfPeople, 60));
            dayBudget += lunch.Cost * req.NumberOfPeople;
            totalFoodCost += lunch.Cost * req.NumberOfPeople;

            // Afternoon attractions (2-3 per day)
            var slots = new[] { "14:30", "16:30" };
            foreach (var slot in slots)
            {
                if (!attractionQueue.TryDequeue(out var attr)) break;
                var cost = attr.EntryFee * req.NumberOfPeople;
                items.Add(new(slot, "Attraction",
                    attr.Name,
                    attr.Description ?? $"{attr.Type} | Duration: {attr.DurationHours}h",
                    cost, (int)(attr.DurationHours * 60)));
                dayBudget += cost;
                totalAttractionCost += cost;
            }

            // Evening: if not last day, one more attraction or leisure
            if (day != req.NumberOfDays && attractionQueue.TryDequeue(out var eve))
            {
                var cost = eve.EntryFee * req.NumberOfPeople;
                items.Add(new("18:30", "Attraction", eve.Name,
                    eve.Description ?? eve.Type, cost, (int)(eve.DurationHours * 60)));
                dayBudget += cost;
                totalAttractionCost += cost;
            }
            else if (day != req.NumberOfDays)
            {
                items.Add(new("18:30", "Rest", "Leisure & Local Exploration",
                    "Explore local markets, street food, rest", 200m * req.NumberOfPeople, 90));
                dayBudget += 200m * req.NumberOfPeople;
            }

            // Dinner
            var dinner = GetMeal(restaurants, "Dinner");
            items.Add(new("20:00", "Meal",
                dinner.Name, $"{dinner.CuisineType} | ₹{dinner.Cost}/person",
                dinner.Cost * req.NumberOfPeople, 75));
            dayBudget += dinner.Cost * req.NumberOfPeople;
            totalFoodCost += dinner.Cost * req.NumberOfPeople;

            // Last day: checkout
            if (day == req.NumberOfDays)
            {
                items.Add(new("10:00", "Hotel", "Check-out & Departure",
                    $"Head back home via {travelMode.Name}", 0m, 60));
            }
            else
            {
                // Overnight hotel for non-last days
                var nightCost = hotel != null ? hotel.PricePerNight * req.NumberOfPeople : 0m;
                totalAccomCost += nightCost;
            }

            days.Add(new(day, GetDayTitle(day, req.NumberOfDays, destination.Category.Name), dayBudget,
                items.OrderBy(i => i.TimeSlot).ToList()));
        }

        // Budget breakdown
        var miscCost = (budgetTier.MaxPerDay * req.NumberOfDays * req.NumberOfPeople) * 0.08m;
        var transportCost = req.DistanceKm.HasValue ? req.DistanceKm.Value * travelMode.CostPerKm * req.NumberOfPeople * 2 : 500m;
        var totalEstimated = totalAttractionCost + totalFoodCost + totalAccomCost + miscCost + transportCost;

        var breakdowns = new List<BudgetBreakdownDto>
        {
            new(0, "Transport",      transportCost,      null, $"via {travelMode.Name}",          Pct(transportCost,      totalEstimated)),
            new(0, "Accommodation",  totalAccomCost,     null, $"{req.NumberOfDays - 1} nights",  Pct(totalAccomCost,     totalEstimated)),
            new(0, "Food & Dining",  totalFoodCost,      null, "Meals per day",                   Pct(totalFoodCost,      totalEstimated)),
            new(0, "Attractions",    totalAttractionCost,null, "Entry fees, activities",          Pct(totalAttractionCost,totalEstimated)),
            new(0, "Miscellaneous",  miscCost,           null, "Shopping, tips, emergency",       Pct(miscCost,           totalEstimated)),
        };

        var summary = new BudgetSummaryDto(
            totalEstimated,
            0m,
            totalEstimated / req.NumberOfPeople,
            totalEstimated / req.NumberOfDays,
            totalEstimated / req.NumberOfDays / req.NumberOfPeople <= budgetTier.MaxPerDay
        );

        return new GeneratedPlanDto(
            $"{req.NumberOfDays}-Day {destination.Category.Name} Trip to {destination.Name}",
            days, breakdowns, summary,
            GetTravelTips(destination.Category.Name),
            GetPackingList(destination.Category.Name)
        );
    }

    // ---- Save plan ----
    public async Task<TripPlanDetailDto> SaveGeneratedPlanAsync(Guid userId, CreateTripPlanRequest req, GeneratedPlanDto generated)
    {
        var plan = new TripPlan
        {
            UserId = userId,
            DestinationId = req.DestinationId,
            Title = req.Title,
            StartDate = req.StartDate,
            EndDate = req.EndDate,
            NumberOfPeople = req.NumberOfPeople,
            BudgetTierId = req.BudgetTierId,
            TravelModeId = req.TravelModeId,
            DistanceKm = req.DistanceKm,
            Notes = req.Notes,
            TotalEstimate = generated.BudgetSummary.TotalEstimated,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        db.TripPlans.Add(plan);
        await db.SaveChangesAsync();

        // Save itinerary days
        for (int i = 0; i < generated.Days.Count; i++)
        {
            var gDay = generated.Days[i];
            var day = new TripItineraryDay
            {
                TripPlanId = plan.Id,
                DayNumber = gDay.DayNumber,
                DayDate = req.StartDate.AddDays(i),
                DayTitle = gDay.DayTitle,
                DayBudget = gDay.DayBudget
            };
            db.TripItineraryDays.Add(day);
            await db.SaveChangesAsync();

            int sortOrder = 0;
            foreach (var item in gDay.Items)
            {
                db.TripItineraryItems.Add(new TripItineraryItem
                {
                    DayId = day.Id,
                    TimeSlot = TimeOnly.Parse(item.TimeSlot),
                    ActivityType = item.ActivityType,
                    Title = item.Title,
                    Description = item.Description,
                    EstimatedCost = item.EstimatedCost,
                    DurationMinutes = item.DurationMinutes,
                    SortOrder = sortOrder++
                });
            }
        }

        // Save budget breakdown
        foreach (var bd in generated.BudgetBreakdowns)
        {
            db.TripBudgetBreakdowns.Add(new TripBudgetBreakdown
            {
                TripPlanId = plan.Id,
                Category = bd.Category,
                EstimatedAmount = bd.EstimatedAmount,
                Notes = bd.Notes
            });
        }

        await db.SaveChangesAsync();
        return await GetTripPlanAsync(plan.Id, userId) ?? throw new Exception("Failed to retrieve saved plan");
    }

    // ---- Get single plan ----
    public async Task<TripPlanDetailDto?> GetTripPlanAsync(int id, Guid userId)
    {
        var plan = await db.TripPlans
            .Include(t => t.Destination).ThenInclude(d => d.Category)
            .Include(t => t.BudgetTier)
            .Include(t => t.TravelMode)
            .Include(t => t.ItineraryDays).ThenInclude(d => d.Items)
            .Include(t => t.BudgetBreakdowns)
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId);

        if (plan == null) return null;

        var totalEstimated = plan.BudgetBreakdowns.Sum(b => b.EstimatedAmount);
        var totalActual = plan.BudgetBreakdowns.Sum(b => b.ActualAmount ?? 0m);

        return new TripPlanDetailDto(
            plan.Id, plan.Title,
            MapToListDto(plan.Destination),
            plan.StartDate, plan.EndDate,
            (plan.EndDate.DayNumber - plan.StartDate.DayNumber) + 1,
            plan.NumberOfPeople,
            plan.BudgetTier.Name, plan.TravelMode.Name,
            plan.DistanceKm, plan.Status,
            plan.TotalEstimate, plan.Notes,
            plan.ItineraryDays.OrderBy(d => d.DayNumber).Select(d => new ItineraryDayDto(
                d.Id, d.DayNumber, d.DayDate, d.DayTitle, d.DayBudget, d.Notes,
                d.Items.OrderBy(i => i.SortOrder).Select(i => new ItineraryItemDto(
                    i.Id, i.TimeSlot.ToString("HH:mm"), i.ActivityType,
                    i.Title, i.Description, i.EstimatedCost, i.DurationMinutes, i.SortOrder
                )).ToList()
            )).ToList(),
            plan.BudgetBreakdowns.Select(b => new BudgetBreakdownDto(
                b.Id, b.Category, b.EstimatedAmount, b.ActualAmount, b.Notes,
                totalEstimated > 0 ? Math.Round(b.EstimatedAmount / totalEstimated * 100, 1) : 0
            )).ToList(),
            new BudgetSummaryDto(totalEstimated, totalActual,
                plan.NumberOfPeople > 0 ? totalEstimated / plan.NumberOfPeople : 0,
                (plan.EndDate.DayNumber - plan.StartDate.DayNumber) + 1 > 0 ? totalEstimated / ((plan.EndDate.DayNumber - plan.StartDate.DayNumber) + 1) : 0,
                true),
            plan.CreatedAt
        );
    }

    // ---- List user plans ----
    public async Task<List<TripPlanSummaryDto>> GetUserTripsAsync(Guid userId)
    {
        return await db.TripPlans
            .Include(t => t.Destination).ThenInclude(d => d.Category)
            .Include(t => t.BudgetTier)
            .Include(t => t.TravelMode)
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TripPlanSummaryDto(
                t.Id, t.Title, t.Destination.Name, t.Destination.State,
                t.Destination.Category.Name, t.Destination.Category.Icon,
                t.StartDate, t.EndDate,
                (t.EndDate.DayNumber - t.StartDate.DayNumber) + 1,
                t.NumberOfPeople, t.BudgetTier.Name, t.TravelMode.Name,
                t.Status, t.TotalEstimate, t.CreatedAt
            )).ToListAsync();
    }

    public async Task<bool> DeleteTripPlanAsync(int id, Guid userId)
    {
        var plan = await db.TripPlans.FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId);
        if (plan == null) return false;
        db.TripPlans.Remove(plan);
        await db.SaveChangesAsync();
        return true;
    }

    // ---- Helpers ----
    private static decimal Pct(decimal part, decimal total) =>
        total > 0 ? Math.Round(part / total * 100, 1) : 0;

    private static (string Name, string CuisineType, decimal Cost) GetMeal(
        List<DestinationRestaurant> restaurants, string mealType)
    {
        var r = restaurants.Count > 0 ? restaurants[Random.Shared.Next(restaurants.Count)] : null;
        return r != null
            ? (r.Name, r.CuisineType, r.AvgMealCost)
            : (mealType == "Lunch" ? "Local Dhaba" : "Hotel Restaurant", "Local", mealType == "Lunch" ? 150 : 250);
    }

    private static string GetDayTitle(int day, int total, string category) => (day, total, category) switch
    {
        (1, _, _) => "Arrival & First Impressions",
        var (d, t, _) when d == t => "Final Memories & Departure",
        (_, _, "Pilgrimage") => "Divine Darshan Day",
        (_, _, "NaturalScenery") => "Into the Wild",
        (_, _, "ThemePark") => "Thrills & Excitement",
        (_, _, "MonumentCity") => "Heritage & History",
        (_, _, "BeachDestination") => "Sun, Sand & Serenity",
        _ => $"Day {day} Exploration"
    };

    private static List<string> GetTravelTips(string category) => category switch
    {
        "Pilgrimage" => ["Book darshan tickets online in advance", "Dress modestly — cover head and shoulders", "Carry cash for prasad and donations", "Start early to avoid long queues", "Respect photography restrictions"],
        "NaturalScenery" => ["Pack layers — temperatures vary drastically", "Carry a first-aid kit and medicines", "Download offline maps before heading out", "Book permits for restricted zones early", "Hire local guides for treks"],
        "ThemePark" => ["Arrive at opening time to beat crowds", "Book combo tickets online for discounts", "Carry a refillable water bottle", "Wear comfortable shoes", "Check height/age restrictions for rides"],
        "MonumentCity" => ["Hire ASI-certified guides for context", "Photography permits differ per monument", "Early morning visits give best lighting", "Carry student/senior ID for discounts", "Avoid peak summer noon visits"],
        "BeachDestination" => ["Check tide timings before beach activities", "Apply reef-safe sunscreen", "Book water sports in advance", "Keep valuables in hotel safe", "Carry a light waterproof bag"],
        _ => ["Book accommodations in advance", "Carry local currency", "Keep emergency contacts handy", "Travel insurance is recommended", "Respect local customs"]
    };

    private static List<string> GetPackingList(string category) => category switch
    {
        "Pilgrimage" => ["Comfortable walking shoes", "Traditional modest clothing", "Small prayer items", "Reusable bag for prasad", "Hand sanitizer & mask"],
        "NaturalScenery" => ["Trekking boots", "Windproof jacket", "Sunscreen & sunglasses", "Rain poncho", "Power bank & torch"],
        "ThemePark" => ["Comfortable sneakers", "Light change of clothes", "Waterproof phone pouch", "Small backpack", "Energy snacks"],
        "MonumentCity" => ["Comfortable walking shoes", "Hat or cap", "Light cotton clothes", "Camera with extra battery", "Small guidebook"],
        "BeachDestination" => ["Swimwear & flip flops", "Sunscreen SPF 50+", "Beach towel", "Snorkeling gear (optional)", "Light linen clothes"],
        _ => ["Comfortable clothes", "Toiletries", "First aid kit", "Power bank", "Travel documents"]
    };

    private static DestinationListDto MapToListDto(Destination d) => new(
        d.Id, d.Name, d.State, d.Country,
        d.Category.Name, d.Category.Icon, d.Category.ColorHex,
        d.Description, d.AvgRating, d.ImageUrl, d.Tags,
        $"Month {d.BestMonthsStart} – Month {d.BestMonthsEnd}", 0
    );
}

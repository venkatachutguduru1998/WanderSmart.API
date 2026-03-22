// ===== WanderSmart.API/DTOs/AuthDTOs.cs =====
namespace WanderSmart.API.DTOs
{

    public record RegisterRequest(
        string FirstName,
        string LastName,
        string Email,
        string Password,
        string? PhoneNumber,
        string? City
    );

    public record LoginRequest(string Email, string Password);

    public record AuthResponse(
        Guid UserId,
        string FirstName,
        string LastName,
        string Email,
        string AccessToken,
        string RefreshToken,
        DateTime ExpiresAt
    );

    public record RefreshTokenRequest(string RefreshToken);

    // ===== WanderSmart.API/DTOs/DestinationDTOs.cs =====
    //namespace WanderSmart.API.DTOs;

    public record DestinationCategoryDto(int Id, string Name, string Icon, string Description, string ColorHex, int Count);

    public record DestinationListDto(
        int Id,
        string Name,
        string State,
        string Country,
        string CategoryName,
        string CategoryIcon,
        string CategoryColor,
        string Description,
        decimal AvgRating,
        string? ImageUrl,
        string? Tags,
        string BestSeason,
        int AttractionCount
    );

    public record DestinationDetailDto(
        int Id,
        string Name,
        string State,
        string Country,
        DestinationCategoryDto Category,
        string Description,
        decimal AvgRating,
        string? ImageUrl,
        string[] Tags,
        string BestSeason,
        List<AttractionDto> Attractions,
        List<HotelDto> Hotels,
        List<RestaurantDto> Restaurants,
        List<ReviewDto> RecentReviews,
        BudgetEstimateDto BudgetEstimate
    );

    public record AttractionDto(
        int Id,
        string Name,
        string Type,
        decimal EntryFee,
        decimal DurationHours,
        string? Description,
        string? OpenTime,
        string? CloseTime,
        bool IsMustVisit
    );

    public record HotelDto(
        int Id,
        string Name,
        string BudgetTier,
        decimal PricePerNight,
        decimal Rating,
        string? Address,
        string? Amenities
    );

    public record RestaurantDto(
        int Id,
        string Name,
        string CuisineType,
        string BudgetTier,
        decimal AvgMealCost,
        decimal Rating,
        string? Specialty
    );

    public record ReviewDto(
        int Id,
        string UserName,
        int Rating,
        string? ReviewText,
        DateTime CreatedAt
    );

    public record BudgetEstimateDto(
        decimal MinPerDay,
        decimal MaxPerDay,
        decimal AvgPerDay
    );

    // ===== WanderSmart.API/DTOs/TripPlanDTOs.cs =====
    //namespace WanderSmart.API.DTOs;

    public record CreateTripPlanRequest(
        int DestinationId,
        string Title,
        DateOnly StartDate,
        DateOnly EndDate,
        int NumberOfPeople,
        int BudgetTierId,
        int TravelModeId,
        decimal? DistanceKm,
        string? Notes
    );

    public record UpdateTripPlanRequest(
        string Title,
        DateOnly StartDate,
        DateOnly EndDate,
        int NumberOfPeople,
        int BudgetTierId,
        int TravelModeId,
        decimal? DistanceKm,
        string? Notes,
        string Status
    );

    public record TripPlanSummaryDto(
        int Id,
        string Title,
        string DestinationName,
        string DestinationState,
        string CategoryName,
        string CategoryIcon,
        DateOnly StartDate,
        DateOnly EndDate,
        int NumberOfDays,
        int NumberOfPeople,
        string BudgetTier,
        string TravelMode,
        string Status,
        decimal? TotalEstimate,
        DateTime CreatedAt
    );

    public record TripPlanDetailDto(
        int Id,
        string Title,
        DestinationListDto Destination,
        DateOnly StartDate,
        DateOnly EndDate,
        int NumberOfDays,
        int NumberOfPeople,
        string BudgetTier,
        string TravelMode,
        decimal? DistanceKm,
        string Status,
        decimal? TotalEstimate,
        string? Notes,
        List<ItineraryDayDto> ItineraryDays,
        List<BudgetBreakdownDto> BudgetBreakdowns,
        BudgetSummaryDto BudgetSummary,
        DateTime CreatedAt
    );

    public record ItineraryDayDto(
        int Id,
        int DayNumber,
        DateOnly? DayDate,
        string DayTitle,
        decimal DayBudget,
        string? Notes,
        List<ItineraryItemDto> Items
    );

    public record ItineraryItemDto(
        int Id,
        string TimeSlot,
        string ActivityType,
        string Title,
        string? Description,
        decimal EstimatedCost,
        int DurationMinutes,
        int SortOrder
    );

    public record BudgetBreakdownDto(
        int Id,
        string Category,
        decimal EstimatedAmount,
        decimal? ActualAmount,
        string? Notes,
        decimal Percentage
    );



    public record BudgetSummaryDto(
        decimal TotalEstimated,
        decimal TotalActual,
        decimal PerPersonEstimated,
        decimal PerDayEstimated,
        bool IsWithinBudgetTier
    );


    // ===== WanderSmart.API/DTOs/PlannerDTOs.cs =====
    //namespace WanderSmart.API.DTOs;

    public record GeneratePlanRequest(
        int DestinationId,
        int NumberOfDays,
        int NumberOfPeople,
        int BudgetTierId,
        int TravelModeId,
        decimal? DistanceKm,
        string[]? Preferences   // ["temples", "food", "shopping"]
    );

    public record GeneratedPlanDto(
        string PlanTitle,
        List<GeneratedDayDto> Days,
        List<BudgetBreakdownDto> BudgetBreakdowns,
        BudgetSummaryDto BudgetSummary,
        List<string> TravelTips,
        List<string> PackingList
    );

    public record GeneratedDayDto(
        int DayNumber,
        string DayTitle,
        decimal DayBudget,
        List<GeneratedItemDto> Items
    );

    public record GeneratedItemDto(
        string TimeSlot,
        string ActivityType,
        string Title,
        string Description,
        decimal EstimatedCost,
        int DurationMinutes
    );

    // ===== WanderSmart.API/DTOs/CommonDTOs.cs =====
    //namespace WanderSmart.API.DTOs;

    public record BudgetTierDto(int Id, string Name, decimal MinPerDay, decimal MaxPerDay, string Description);
    public record TravelModeDto(int Id, string Name, decimal CostPerKm, string Icon);
    public record WishlistDto(int Id, int DestinationId, string DestinationName, string State, string CategoryIcon, DateTime AddedAt);
    public record AddReviewRequest(int DestinationId, int? TripPlanId, int Rating, string? ReviewText);

    public record PagedResult<T>(List<T> Items, int Total, int Page, int PageSize, int TotalPages);
    public record ApiResponse<T>(bool Success, string? Message, T? Data);
    public record ApiError(string Message, string? Details = null);


}

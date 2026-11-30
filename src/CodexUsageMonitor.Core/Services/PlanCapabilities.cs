namespace CodexUsageMonitor.Core.Services;

public static class PlanCapabilities
{
    public static string DisplayName(string? planType) => planType?.ToLowerInvariant() switch
    {
        "plus" => "Plus",
        "pro" or "prolite" => "Pro",
        "team" => "Team",
        "business" or "self_serve_business_prolite" or "self_serve_business_usage_based" => "Business",
        "enterprise" or "ent26" or "enterprise_cbp_automation" or "enterprise_cbp_usage_based" => "Enterprise",
        "edu" or "edu_plus" or "edu_pro" => "Edu",
        "free" => "Free",
        "go" => "Go",
        _ => "未知套餐"
    };
}

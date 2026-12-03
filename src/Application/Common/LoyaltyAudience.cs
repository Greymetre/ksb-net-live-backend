namespace Application.Common;

/// <summary>Loyalty screens are split into a Retailer tab and an Influencer tab by the scheme's
/// customer type. The request sends <c>audience=retailer|influencer</c>; nothing (or anything
/// else) keeps every row, as before.
///
/// Influencer = data under a scheme whose customer type is Influencer.
/// Retailer   = everything else - Retailer schemes, and data with no scheme - so no row falls
///              out of both tabs.</summary>
public static class LoyaltyAudience
{
    public const string InfluencerSchemeType = "Influencer";

    /// <summary>true for the Influencer tab, false for the Retailer tab, null = no split.</summary>
    public static bool? IsInfluencer(string? audience) => audience?.Trim().ToLowerInvariant() switch
    {
        "influencer" => true,
        "retailer" => false,
        _ => null
    };
}

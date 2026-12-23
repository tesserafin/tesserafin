using System.Text.Json.Serialization;

namespace Tesserafin.Model.Entities;

/// <summary>
/// A parental rating as a number that can be compared.
/// </summary>
public class ParentalRatingScore
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ParentalRatingScore"/> class.
    /// </summary>
    /// <param name="score">The score.</param>
    /// <param name="subScore">The sub score.</param>
    public ParentalRatingScore(int score, int? subScore)
    {
        Score = score;
        SubScore = subScore;
    }

    /// <summary>
    /// Gets or sets the score.
    /// </summary>
    [JsonPropertyName("score")]
    public int Score { get; set; }

    /// <summary>
    /// Gets or sets the sub score.
    /// </summary>
    [JsonPropertyName("subScore")]
    public int? SubScore { get; set; }
}

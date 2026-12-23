namespace Tesserafin.Model.Configuration
{
    /// <summary>
    /// A path prefix to replace, and what replaces it.
    /// </summary>
    public class PathSubstitution
    {
        /// <summary>
        /// Gets or sets the value to substitute.
        /// </summary>
        public string From { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the value to substitution with.
        /// </summary>
        public string To { get; set; } = string.Empty;
    }
}

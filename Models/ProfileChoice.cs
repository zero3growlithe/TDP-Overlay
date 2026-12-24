namespace TdpOverlay.Models
{
    /// <summary>Entry in the machine-default profile picker; an empty id means "no default".</summary>
    public sealed class ProfileChoice
    {
        public string Id { get; set; } = string.Empty;

        public string Label { get; set; } = string.Empty;

        public override string ToString()
        {
            return Label;
        }
    }
}

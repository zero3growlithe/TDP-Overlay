namespace TdpOverlay.Models
{
    /// <summary>Row shown in the main window's profile list.</summary>
    public sealed class ProfileRow
    {
        public ProfileRow(TdpProfile profile, string flags)
        {
            Profile = profile;
            Flags = flags;
        }

        public TdpProfile Profile { get; private set; }

        public string AppName
        {
            get
            {
                return Profile.AppName.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase)
                    ? Profile.AppName
                    : Profile.AppName + ".exe";
            }
        }

        public string Name
        {
            get { return Profile.Name; }
        }

        public string Summary
        {
            get { return Profile.Summary; }
        }

        public string AppPath
        {
            get { return string.IsNullOrEmpty(Profile.AppPath) ? "(matched by executable name)" : Profile.AppPath; }
        }

        public string Flags { get; private set; }

        public string Id
        {
            get { return Profile.Id; }
        }
    }
}

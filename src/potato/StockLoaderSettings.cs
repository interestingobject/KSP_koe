namespace KerbalOverEngineering.Options
{
    // Keep the feature keys and ownership checks of the standalone 0.17.10 loaders.
    public static class Settings
    {
        public static bool Enabled(string name)
        {
#if POTATO_PNG
            return name == "Stock.PngPipeline" && SoeCommunityOwnership.Available(name);
#elif POTATO_PQS
            return name == "Stock.PqsNoisePreparation" && SoeCommunityOwnership.Available(name);
#else
            return (name == "Stock.DdsDirectUpload" || name == "Stock.DdsPrefetch") &&
                SoeCommunityOwnership.Available(name);
#endif
        }
    }
}

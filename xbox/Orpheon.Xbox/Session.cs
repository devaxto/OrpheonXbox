// SPDX-License-Identifier: GPL-3.0-only
using Windows.Foundation.Collections;
using Windows.Storage;

namespace Orpheon.Xbox
{
    /// <summary>First-run / account state, matching Android TV + phone account choice.</summary>
    internal static class Session
    {
        public const string ProviderNone = "none";
        public const string ProviderYtm = "ytmusic";

        private static IPropertySet Values => ApplicationData.Current.LocalSettings.Values;

        public static bool Onboarded
        {
            get => Values.ContainsKey("onboarded") && Values["onboarded"] is bool b && b;
            set => Values["onboarded"] = value;
        }

        public static string AccountProvider
        {
            get => Values.ContainsKey("account_provider") ? (Values["account_provider"] as string) ?? ProviderNone : ProviderNone;
            set => Values["account_provider"] = value ?? ProviderNone;
        }

        public static bool YtmSignedIn
        {
            get => Values.ContainsKey("ytm_signed_in") && Values["ytm_signed_in"] is bool b && b;
            set => Values["ytm_signed_in"] = value;
        }

        public static string DisplayName
        {
            get => Values.ContainsKey("display_name") ? (Values["display_name"] as string) ?? "Xbox" : "Xbox";
            set => Values["display_name"] = string.IsNullOrWhiteSpace(value) ? "Xbox" : value.Trim();
        }

        public static void CompleteOnboarding(string provider)
        {
            AccountProvider = provider;
            Onboarded = true;
        }
    }
}

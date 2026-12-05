// SPDX-License-Identifier: GPL-3.0-only
using System;
using Windows.Storage;

namespace Orpheon.Xbox
{
    /// <summary>First-run / account state, matching Android TV + phone account choice.</summary>
    internal static class Session
    {
        public const string ProviderNone = "none";
        public const string ProviderYtm = "ytmusic";

        private static ApplicationDataContainer Values => ApplicationData.Current.LocalSettings.Values;

        public static bool Onboarded
        {
            get => Values["onboarded"] as bool? == true;
            set => Values["onboarded"] = value;
        }

        public static string AccountProvider
        {
            get => (Values["account_provider"] as string) ?? ProviderNone;
            set => Values["account_provider"] = value ?? ProviderNone;
        }

        public static bool YtmSignedIn
        {
            get => Values["ytm_signed_in"] as bool? == true;
            set => Values["ytm_signed_in"] = value;
        }

        public static string DisplayName
        {
            get => (Values["display_name"] as string) ?? "Xbox";
            set => Values["display_name"] = string.IsNullOrWhiteSpace(value) ? "Xbox" : value.Trim();
        }

        public static void CompleteOnboarding(string provider)
        {
            AccountProvider = provider;
            Onboarded = true;
        }
    }
}

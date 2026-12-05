// SPDX-License-Identifier: GPL-3.0-only
using System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Orpheon.Xbox
{
    public sealed partial class LoginPage : Page
    {
        private PassReceive pass;

        public LoginPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            pass?.Dispose();
            pass = null;
            base.OnNavigatedFrom(e);
        }

        private void ContinueNoneClicked(object sender, RoutedEventArgs e)
        {
            Session.YtmSignedIn = false;
            Session.CompleteOnboarding(Session.ProviderNone);
            Frame.Navigate(typeof(MainPage));
        }

        private void YtmClicked(object sender, RoutedEventArgs e)
        {
            ChoicePanel.Visibility = Visibility.Collapsed;
            PassPanel.Visibility = Visibility.Collapsed;
            YtmPanel.Visibility = Visibility.Visible;
            YtmStatus.Text = "Complete Google sign-in, then wait for music.youtube.com…";
            YtmWeb.Navigate(new Uri(
                "https://accounts.google.com/ServiceLogin?ltmpl=music&service=youtube&passive=true" +
                "&continue=https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26next%3Dhttps%253A%252F%252Fmusic.youtube.com%252F"));
        }

        private async void YtmNavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            var url = args.Uri?.AbsoluteUri ?? "";
            if (url == "https://music.youtube.com" || url.StartsWith("https://music.youtube.com/", StringComparison.Ordinal))
            {
                try
                {
                    var cookies = await sender.InvokeScriptAsync("eval", new[] { "document.cookie" });
                    var signed = cookies != null && (cookies.Contains("SAPISID=") || cookies.Contains("__Secure-3PAPISID="));
                    Session.YtmSignedIn = signed;
                    Session.CompleteOnboarding(Session.ProviderYtm);
                    YtmStatus.Text = signed ? "Signed in. Opening Orpheon…" : "Opened YouTube Music. Opening Orpheon…";
                    Frame.Navigate(typeof(MainPage));
                }
                catch (Exception)
                {
                    Session.YtmSignedIn = false;
                    Session.CompleteOnboarding(Session.ProviderYtm);
                    Frame.Navigate(typeof(MainPage));
                }
            }
        }

        private async void PassClicked(object sender, RoutedEventArgs e)
        {
            ChoicePanel.Visibility = Visibility.Collapsed;
            YtmPanel.Visibility = Visibility.Collapsed;
            PassPanel.Visibility = Visibility.Visible;
            PassStatus.Text = "Starting receiver…";
            pass?.Dispose();
            pass = new PassReceive();
            pass.Completed += from => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                PassStatus.Text = "Received from " + from + ". Opening Orpheon…";
                Session.CompleteOnboarding(Session.AccountProvider);
                Frame.Navigate(typeof(MainPage));
            });
            pass.Failed += () => _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                PassStatus.Text = "Timed out or no network. Check Wi‑Fi and try again.";
            });
            try
            {
                await pass.StartAsync(Session.DisplayName);
                PassInviteText.Text = pass.InviteText;
                PassQr.Source = QrImage.Create(pass.InviteText);
                PassStatus.Text = "Waiting for the phone…";
            }
            catch (Exception ex)
            {
                PassStatus.Text = "Cannot listen on the LAN: " + ex.Message;
            }
        }

        private void BackToChoiceClicked(object sender, RoutedEventArgs e)
        {
            pass?.Dispose();
            pass = null;
            YtmPanel.Visibility = Visibility.Collapsed;
            PassPanel.Visibility = Visibility.Collapsed;
            ChoicePanel.Visibility = Visibility.Visible;
        }
    }
}

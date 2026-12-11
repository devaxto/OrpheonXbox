// SPDX-License-Identifier: GPL-3.0-only
using Windows.ApplicationModel.Activation;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Orpheon.Xbox
{
    sealed partial class App : Application
    {
        public App()
        {
            InitializeComponent();
            RequiresPointerMode = ApplicationRequiresPointerMode.WhenRequested;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            ApplicationView.GetForCurrentView().SetDesiredBoundsMode(ApplicationViewBoundsMode.UseVisible);

            if (!(Window.Current.Content is Frame root))
            {
                root = new Frame();
                Window.Current.Content = root;
            }

            if (root.Content == null)
            {
                if (Session.Onboarded)
                    root.Navigate(typeof(MainPage));
                else
                    root.Navigate(typeof(LoginPage));
            }

            Window.Current.Activate();
        }
    }
}

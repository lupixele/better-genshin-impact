using BetterGenshinImpact.ViewModel.Pages;

namespace BetterGenshinImpact.View.Pages
{
    public partial class HomePage
    {
        public HomePageViewModel ViewModel { get; }

        public HomePage(HomePageViewModel viewModel, HotKeyPageViewModel hotKeyPageViewModel)
        {
            DataContext = ViewModel = viewModel;
            InitializeComponent();

            // hotKeyPageViewModel is placed here to initialize the hotkey on the home page.
        }
    }
}
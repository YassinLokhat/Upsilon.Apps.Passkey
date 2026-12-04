using System.Windows;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Shared issues list alert (passkey quality, security settings, …). It offers User settings
   /// but not App Settings: these alerts belong to an open vault, and App Settings only opens
   /// from the login window.
   /// </summary>
   internal partial class IssuesAlertView : Window, IDisposable, ILanguageAware
   {
      private readonly IDisposable _viewModel;
      private bool _disposed;

      protected IssuesAlertView(IDisposable viewModel)
      {
         ArgumentNullException.ThrowIfNull(viewModel);

         InitializeComponent();
         DataContext = _viewModel = viewModel;
         Loaded += (_, _) => this.PostLoadSetup();
         Closed += (_, _) => Dispose();

         switch (viewModel)
         {
            case PasskeyQualityAlertViewModel passkey:
               passkey.OpenUserSettingsRequested += (_, _) => UserSettingsView.ShowUserSettings();
               passkey.CloseRequested += (_, _) => Close();
               break;
            case SecuritySettingsAlertViewModel security:
               security.OpenUserSettingsRequested += (_, _) => UserSettingsView.ShowUserSettings();
               security.CloseRequested += (_, _) => Close();
               break;
         }
      }

      public void OnLanguageChanged()
      {
         if (_viewModel is ILanguageRefreshable languageAware)
         {
            languageAware.OnLanguageChanged();
         }
      }

      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;
         _viewModel.Dispose();
         GC.SuppressFinalize(this);
      }
   }

   /// <summary>Passkey-quality issues alert; distinct type for <see cref="Services.IWindowDialogService"/> singletons.</summary>
   internal sealed class PasskeyQualityAlertView : IssuesAlertView
   {
      internal PasskeyQualityAlertView()
         : base(new PasskeyQualityAlertViewModel())
      {
      }
   }

   /// <summary>Security-settings issues alert; distinct type for <see cref="Services.IWindowDialogService"/> singletons.</summary>
   internal sealed class SecuritySettingsAlertView : IssuesAlertView
   {
      internal SecuritySettingsAlertView()
         : base(new SecuritySettingsAlertViewModel())
      {
      }
   }
}

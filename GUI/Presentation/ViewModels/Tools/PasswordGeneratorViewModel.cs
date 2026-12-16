using System.Text;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools
{
   /// <summary>
   /// Password generator shared by hosts. While a vault with a clipboard
   /// auto-clear is open, a password generated on request (Regenerate or an
   /// option change) is copied to the clipboard as soon as it is shown, if the
   /// generator is still the active window; otherwise it is copied with Copy
   /// only. Results that arrive after a newer request, or after
   /// <see cref="Close"/>, are dropped. Insert copies the password shown and
   /// closes the view with it as <see cref="Result"/>.
   /// </summary>
   internal sealed class PasswordGeneratorViewModel : ObservableObject, IDialogViewModel<string>, IActivationAware, ILanguageRefreshable, IThemeRefreshable
   {
      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      } = _title();

      public void OnLanguageChanged()
         => Title = _title();

      public void OnThemeChanged()
         => OnPropertyChanged(nameof(PasswordState));

      public bool CheckIfLeaked
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               // Checks the password shown (generated, maybe already copied,
               // or typed), or clears its mark once checks are off. Not a new
               // generation: that would replace a password pasted to be checked.
               _scheduleLeakCheck();
            }
         }
      } = true;

      public int PasswordLength
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               GeneratePassword();
            }
         }
      } = 20;

      public string GeneratedPassword
      {
         get;
         set
         {
            if (SetProperty(ref field, value ?? string.Empty))
            {
               // Pasted or edited text must not call sync PasswordLeaked on the
               // UI thread; schedule an async check and paint from cached state.
               _scheduleLeakCheck();
            }
         }
      } = string.Empty;

      public bool IncludeNumerics
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _includeCharactersChanged();
            }
         }
      } = true;

      public bool IncludeSpecialCharacters
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _includeCharactersChanged();
            }
         }
      } = true;

      public bool IncludeLowerCaseAlphabet
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _includeCharactersChanged();
            }
         }
      } = true;

      public bool IncludeUpperCaseAlphabet
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _includeCharactersChanged();
            }
         }
      } = true;

      public string Alphabet
      {
         get;
         set
         {
            if (SetProperty(ref field, value ?? string.Empty))
            {
               GeneratePassword();
            }
         }
      } = string.Empty;

      public FieldVisualState PasswordState
         => FieldVisualStateHelper.ForEditedSecret(isDirty: false, isNotifiedWeak: SecretQuality.IsWeak(GeneratedPassword), isNotifiedLeak: _isLeaked);

      public static bool IsInsertAvailable => AppServices.Session.User is not null;

      public static int ClipboardAutoClearAfter
         => AppServices.Session.User?.Settings.CleaningClipboardTimeout ?? 0;

      /// <summary>
      /// Whether the generator is the active window, kept by the host. A
      /// generated password is copied at once only while it is: a result that
      /// lands after the user went to another window must not replace what
      /// they copied there.
      /// </summary>
      public bool IsActive
      {
         get;
         set
         {
            field = value;

            if (value && !_wasActive)
            {
               // A result that landed before the window was first activated
               // (the password shown on opening) is copied now.
               _wasActive = true;
               if (_pendingCopy is { } target && ReferenceEquals(AppServices.Session.User, target.User))
               {
                  _copy(target.AutoClearAfter);
               }
            }

            _pendingCopy = null;
         }
      }

      /// <summary>
      /// Clipboard auto-clear delay in seconds for a password generated with no
      /// vault open (the login screen), where no user setting applies.
      /// </summary>
      public const int LoginAutoClearAfter = 30;

      public ICommand RegenerateCommand { get; }
      public ICommand CopyCommand { get; }
      public ICommand InsertCommand { get; }

      /// <summary>Raised once, by Insert, after the copy: the host closes the view.</summary>
      public event EventHandler? CloseRequested;

      /// <summary>
      /// The password inserted: set by Insert, even when empty, and null when
      /// the view was closed otherwise. Kept by <see cref="OnClosed"/>.
      /// </summary>
      public string? Result { get; private set; }

      public PasswordGeneratorViewModel()
      {
         Alphabet = _buildAlphabet();
         GeneratePassword();

         RegenerateCommand = new RelayCommand(GeneratePassword);
         CopyCommand = new RelayCommand(_copy);
         InsertCommand = new RelayCommand(_insert);
      }

      // Every option change restarts a generation, and each one may wait on the
      // leak-check service. Stamping the requests lets a slow answer be dropped
      // instead of overwriting the result of the request that came after it.
      private int _generation;

      // Separate from _generation: paste/edit leak checks must not cancel an
      // in-flight regenerate, and a slow leak answer must not paint a newer paste.
      private int _leakCheck;
      private bool _isLeaked;
      private bool _closed;
      private bool _wasActive;
      // A generation that landed before the window was first activated.
      private AutoCopy? _pendingCopy;

      internal void GeneratePassword()
      {
         GeneratedPassword = string.Empty;
         _pendingCopy = null;

         if (!_closed)
         {
            AutoCopy? copy = _autoCopyTarget();
            _ = _generatePasswordAsync(Interlocked.Increment(ref _generation), copy);
         }
      }

      /// <summary>
      /// The vault a generation is copied for (null: no vault open), and its
      /// clipboard auto-clear delay in seconds, both read when the generation starts.
      /// </summary>
      private readonly record struct AutoCopy(IUser? User, int AutoClearAfter);

      /// <summary>
      /// With no vault open (login screen), the copy is cleared after
      /// <see cref="LoginAutoClearAfter"/>. With a vault that never clears the
      /// clipboard, nothing is copied without Copy: an automatic copy would
      /// stay in the clipboard after the generator closes, and after the app exits.
      /// </summary>
      private static AutoCopy? _autoCopyTarget()
      {
         IUser? user = AppServices.Session.User;

         if (user is null)
         {
            return new AutoCopy(null, LoginAutoClearAfter);
         }

         int autoClearAfter = user.Settings.CleaningClipboardTimeout;
         return autoClearAfter > 0 ? new AutoCopy(user, autoClearAfter) : null;
      }

      /// <summary>Drops in-flight results and clears the generated secret when the view closes.</summary>
      public void Close()
      {
         _closed = true;
         _ = Interlocked.Increment(ref _generation);
         _ = Interlocked.Increment(ref _leakCheck);
         _pendingCopy = null;
         GeneratedPassword = string.Empty;
      }

      /// <summary>Calls <see cref="Close"/>; <see cref="Result"/> is kept.</summary>
      public void OnClosed()
         => Close();

      private void _insert()
      {
         // The first Insert closes the view: a later one, or one after Close,
         // must not replace the result or ask to close it again.
         if (_closed || Result is not null)
         {
            return;
         }

         _copy();
         Result = GeneratedPassword;
         CloseRequested?.Invoke(this, EventArgs.Empty);
      }

      private void _copy()
         => _copy(ClipboardAutoClearAfter);

      private void _copy(int autoClearAfter)
      {
         if (!string.IsNullOrEmpty(GeneratedPassword))
         {
            AppServices.Clipboard?.SetText(GeneratedPassword, autoClearAfter);
         }
      }

      private async Task _generatePasswordAsync(int generation, AutoCopy? copy)
      {
         try
         {
            string password = await AppServices.PasswordFactory
               .GeneratePasswordAsync(PasswordLength, Alphabet, CheckIfLeaked)
               .ConfigureAwait(true);

            // Awaiting with the UI context captured means this assignment - and
            // the binding update it raises - happens back on the UI thread.
            if (generation == Volatile.Read(ref _generation))
            {
               GeneratedPassword = password;

               // Ready to paste without pressing Copy, cleared after the vault's
               // delay. Not when the result lands after that vault closed (it
               // would stay in the clipboard) or once the user left the
               // generator (it would replace what they copied elsewhere). A
               // result that lands before the window is first activated is
               // copied on activation. Text typed into the box is copied with
               // Copy only.
               if (copy is { } target
                   && ReferenceEquals(AppServices.Session.User, target.User))
               {
                  if (IsActive)
                  {
                     _copy(target.AutoClearAfter);
                  }
                  else if (!_wasActive)
                  {
                     _pendingCopy = target;
                  }
               }
            }
         }
         catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or InvalidOperationException or ArgumentException or IOException)
         {
            // The exception text is not logged: it may echo generator input.
            AppServices.Log.Error($"Failed to generate a password ({ex.GetType().Name})");
         }
      }

      private void _scheduleLeakCheck()
      {
         _isLeaked = false;
         OnPropertyChanged(nameof(PasswordState));
         _ = _refreshLeakAsync(Interlocked.Increment(ref _leakCheck));
      }

      private async Task _refreshLeakAsync(int stamp)
      {
         if (_closed || !CheckIfLeaked || string.IsNullOrEmpty(GeneratedPassword))
         {
            return;
         }

         string password = GeneratedPassword;

         try
         {
            bool leaked = await AppServices.PasswordFactory
               .PasswordLeakedAsync(password)
               .ConfigureAwait(true);

            if (stamp == Volatile.Read(ref _leakCheck))
            {
               _isLeaked = leaked;
               OnPropertyChanged(nameof(PasswordState));
            }
         }
         catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or InvalidOperationException or ArgumentException or IOException)
         {
            // Fail-open UI: leave the field unmarked rather than flash danger.
            AppServices.Log.Warn($"Leak check failed ({ex.GetType().Name})");
         }
      }

      private void _includeCharactersChanged()
      {
         Alphabet = _buildAlphabet();
      }

      private string _buildAlphabet()
      {
         StringBuilder alphabetBuilder = new();

         if (IncludeNumerics)
         {
            _ = alphabetBuilder.Append(AppServices.PasswordFactory.Numeric);
         }

         if (IncludeUpperCaseAlphabet)
         {
            _ = alphabetBuilder.Append(AppServices.PasswordFactory.UpperAlphabetic);
         }

         if (IncludeLowerCaseAlphabet)
         {
            _ = alphabetBuilder.Append(AppServices.PasswordFactory.LowerAlphabetic);
         }

         if (IncludeSpecialCharacters)
         {
            _ = alphabetBuilder.Append(AppServices.PasswordFactory.SpecialChars);
         }

         return alphabetBuilder.ToString();
      }

      private static string _title()
         => Strings.Format(nameof(Strings.Title_PasswordGenerator), AppServices.Info.Title);
   }
}

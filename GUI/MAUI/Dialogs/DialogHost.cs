using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   /// <summary>
   /// The open dialogs of one window. They are layers of one modal page, not pages of their own: MAUI
   /// only takes away the last page, and not while the app is hidden, whereas a layer goes at once,
   /// covered or not, with the secrets that it shows. UI thread only.
   /// </summary>
   internal sealed class DialogHost
   {
      // How long the empty page stays: the next question of a series comes without a flash.
      private static readonly TimeSpan _patience = TimeSpan.FromMilliseconds(50);

      private readonly Window _window;
      private readonly List<Layer> _layers = [];
      private DialogPage? _page;
      private DialogPage? _stained;
      private bool _isSettling;
      private bool _isGone;

      /// <summary>Follows <paramref name="window"/> until it is destroyed.</summary>
      public DialogHost(Window window)
      {
         ArgumentNullException.ThrowIfNull(window);

         _window = window;
         _window.Activated += (_, _) => _settle();
         _window.PropertyChanged += (_, e) =>
         {
            // MAUI takes the modal pages away with the page they were over, and tells nobody.
            if (e.PropertyName == Window.PageProperty.PropertyName)
            {
               _lose();
            }
         };
         _window.Destroying += (_, _) =>
         {
            _isGone = true;
            _lose();
         };
      }

      /// <summary>
      /// A view of <paramref name="content"/>, over the dialogs already open. Once the window is
      /// destroyed, it closes as soon as it is shown: nobody would answer.
      /// </summary>
      public IDialogHostView CreateView(DialogContent content) => new Layer(this, content);

      private void _show(Layer layer)
      {
         if (_isGone)
         {
            layer.Lose();
            return;
         }

         _layers.Add(layer);
         try
         {
            _page?.Add(layer.Content);
         }
         catch
         {
            // The caller learns it, and does not close what was not shown.
            _close(layer);
            throw;
         }

         _settle();
      }

      private void _close(Layer layer)
      {
         if (!_layers.Remove(layer))
         {
            return;
         }

         try
         {
            _page?.Remove(layer.Content);
         }
         catch (Exception ex) when (UnexpectedErrors.Log(ex, "Taking a dialog away"))
         {
            // Maybe still on screen, with what it shows: the whole page goes.
            _stained = _page;
            _loseLayers();
         }

         if (_layers.Count == 0)
         {
            _ = _window.Dispatcher.DispatchDelayed(_patience, _settle);
         }
      }

      // The window or its page is lost: whoever waits for an answer learns it.
      private void _lose()
      {
         _loseLayers();
         _page = null;
      }

      // The last one first, as the user would leave them. Each one closes on it, except the one that is
      // still being shown: it is taken away here.
      private void _loseLayers()
      {
         while (_layers.Count > 0)
         {
            Layer layer = _layers[^1];
            layer.Lose();
            _close(layer);
         }
      }

      // The page comes and goes in one place, one step at a time: MAUI loses the native window of a page
      // taken away before it has come, and that window would stay over the app for good.
      private async void _settle()
      {
         if (_isSettling)
         {
            return;
         }

         _isSettling = true;
         try
         {
            while (await _stepAsync().ConfigureAwait(true))
            {
               // Decided again from what is there: anything may have changed meanwhile.
            }
         }
         catch (Exception ex) when (UnexpectedErrors.Log(ex, "Showing or closing a dialog"))
         {
            if (_stained is { IsLoaded: true })
            {
               LastResort.End();
            }

            // Nobody waits for a dialog that never appears. A page still on screen goes with the next
            // dialog, or with the back button: it is empty, and darkens the app. One that never came
            // is not kept: what is added to it would not be seen.
            _lose();
            _page = _window.Navigation.ModalStack.OfType<DialogPage>().LastOrDefault(static page => page.IsLoaded);
         }
         finally
         {
            _isSettling = false;
         }
      }

      /// <returns>Whether something was done, so that there may be more to do.</returns>
      private async Task<bool> _stepAsync()
      {
         if (_isGone)
         {
            return false;
         }

         bool isPushed = _page is not null && _window.Navigation.ModalStack.Contains(_page);
         if (_layers.Count > 0 && !isPushed)
         {
            await _window.Navigation.PushModalAsync(_createPage(), animated: false).ConfigureAwait(true);
            return true;
         }

         if (_layers.Count == 0 && isPushed && _canPop())
         {
            // What is shown from now on needs another page.
            _page = null;
            _ = await _window.Navigation.PopModalAsync(animated: false).ConfigureAwait(true);
            return true;
         }

         return false;
      }

      // Once it is on screen, or before MAUI has begun to put it there: that waits while the app is hidden.
      private bool _canPop() => _page is { IsLoaded: true } or { Handler: null };

      private DialogPage _createPage()
      {
         DialogPage page = new();
         page.BackPressed += (_, _) => _goBack();
         page.Loaded += (_, _) =>
         {
            if (ReferenceEquals(page, _page))
            {
               _settle();
            }
            else
            {
               page.Abandon();
            }
         };
         foreach (Layer layer in _layers)
         {
            page.Add(layer.Content);
         }

         _page = page;
         return page;
      }

      private void _goBack()
      {
         if (_layers.Count > 0)
         {
            _layers[^1].Content.GoBack();
         }
         else
         {
            _settle();
         }
      }

      private sealed class Layer : IDialogHostView
      {
         private readonly DialogHost _host;

         public Layer(DialogHost host, DialogContent content)
         {
            ArgumentNullException.ThrowIfNull(content);

            _host = host;
            Content = content;
            Content.Dismissed += (_, _) => Lose();
         }

         public event EventHandler? Closed;

         public DialogContent Content { get; }

         public void Show() => _host._show(this);

         public void Close() => _host._close(this);

         /// <summary>It is over, without an answer.</summary>
         public void Lose() => Closed?.Invoke(this, EventArgs.Empty);
      }
   }
}

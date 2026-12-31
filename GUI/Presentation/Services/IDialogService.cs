using Upsilon.Apps.Passkey.GUI.Presentation.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>Portable dialog / file-picker surface for ViewModels.</summary>
   internal interface IDialogService
   {
      /// <summary>
      /// Asks a question. Given up before any answer, by <paramref name="cancellationToken"/> or with
      /// the vault it is about, it gives <see cref="DialogResult.Cancel"/>, whatever its buttons.
      /// </summary>
      Task<DialogResult> ConfirmAsync(string text, string title, DialogButtons buttons = DialogButtons.YesNo, DialogIcon icon = DialogIcon.Question, CancellationToken cancellationToken = default);

      Task InfoAsync(string text, string title, CancellationToken cancellationToken = default);

      Task WarnAsync(string text, string title, CancellationToken cancellationToken = default);

      Task ErrorAsync(string text, string title, CancellationToken cancellationToken = default);

      Task<string?> PickBrowseFolderAsync(string title, string defaultPath, CancellationToken cancellationToken = default);

      /// <summary>Asks for a file to read; <c>null</c> when the user cancels.</summary>
      /// <param name="filter">
      /// Win32 file filter, labels and patterns alternating, such as
      /// <c>"Label|*.a;*.b|Other|*.c"</c> (the <c>Filter_*</c> resources). A host
      /// whose pickers take extensions reads it with <see cref="FileFilter.Parse"/>.
      /// </param>
      /// <param name="title">Title of the picker.</param>
      /// <param name="cancellationToken">Cancels the request where the host supports it; the WPF pickers ignore it.</param>
      Task<string?> PickOpenFileAsync(string filter, string title, CancellationToken cancellationToken = default);

      /// <summary>Asks for a file to write; <c>null</c> when the user cancels.</summary>
      /// <param name="filter">
      /// Win32 file filter, labels and patterns alternating, such as
      /// <c>"Label|*.a;*.b|Other|*.c"</c> (the <c>Filter_*</c> resources). A host
      /// whose pickers take extensions reads it with <see cref="FileFilter.Parse"/>.
      /// </param>
      /// <param name="title">Title of the picker.</param>
      /// <param name="defaultFileName">File name suggested, if any.</param>
      /// <param name="initialDirectory">Folder shown first, if any.</param>
      /// <param name="cancellationToken">Cancels the request where the host supports it; the WPF pickers ignore it.</param>
      Task<string?> PickSaveFileAsync(string filter, string title, string? defaultFileName = null, string? initialDirectory = null, CancellationToken cancellationToken = default);

      /// <summary>
      /// Shows the host view registered for the request type and completes when
      /// it closes; <c>default</c> when cancelled or when the host has no view
      /// for this request yet.
      /// </summary>
      /// <remarks>
      /// <list type="bullet">
      /// <item>A token already cancelled shows nothing and gives <c>default</c>.</item>
      /// <item>A view shown while a vault is open must not outlive that
      /// session: the host closes it when the session ends (logout, lock,
      /// deletion), and its result may then be <c>default</c>, since nothing
      /// may be applied to the closed vault. The WPF host closes a modal view
      /// with the window that owns it (the vault window, or a view over it), and
      /// the vault window closes the activities and alerts.</item>
      /// <item>A view shown from the login screen is not tied to a session. A
      /// host whose app the system can hide closes it, and the questions, when
      /// the user comes back too late (<see cref="AppBackground.ReturnedLate"/>);
      /// a message stays until it is read.</item>
      /// <item>A view that only shows something (QR code, settings, activities,
      /// alerts) gives <c>true</c>. Activities and alerts open next to the other
      /// views and give it once shown; a new request re-targets the one already
      /// open.</item>
      /// <item>A request with no view is logged by its type name only, never
      /// with its content (it may hold secrets), and gives <c>default</c>.</item>
      /// </list>
      /// </remarks>
      /// <typeparam name="TResult">Value the view returns.</typeparam>
      /// <param name="request">What to show; its type selects the view.</param>
      /// <param name="cancellationToken">Cancels the request; the WPF host checks it only before showing the view.</param>
      Task<TResult?> ShowAsync<TResult>(IViewRequest<TResult> request, CancellationToken cancellationToken = default);
   }
}

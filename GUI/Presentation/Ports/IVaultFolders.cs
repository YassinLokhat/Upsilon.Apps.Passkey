namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// The folders the user granted, on a host without file-system paths. A folder is
   /// an opaque address, a file is a name inside it. Every call blocks, sometimes for
   /// seconds: it runs in the session's queue, one at a time, never on the UI thread. A
   /// call that lasts more than a minute fails, or the queue would never end.
   /// The only exception is <see cref="VaultFolderException"/>. A name borne by two
   /// files is a failure.
   /// </summary>
   internal interface IVaultFolders
   {
      /// <summary>The folder's own name, never its address. <see cref="Localization.NameText"/> shows it.</summary>
      string GetDisplayName(string folder);

      /// <summary>Names of the files directly in the folder: all of them, or it throws.</summary>
      IReadOnlyList<string> List(string folder);

      /// <summary>The whole content, or <c>null</c> when it is longer than <paramref name="maxBytes"/>.</summary>
      byte[]? Read(string folder, string name, int maxBytes);

      /// <summary>
      /// Creates a file, writes it, syncs it and closes it. Never replaces a file.
      /// </summary>
      /// <returns>The name it got: another one when <paramref name="name"/> was taken.</returns>
      string Create(string folder, string name, byte[] content);

      /// <summary>
      /// Renames a file. Never replaces another one, even one that appeared a moment ago: the
      /// file gets another name, or the call fails.
      /// </summary>
      /// <returns>The name it got.</returns>
      string Rename(string folder, string name, string newName);

      /// <summary>Makes a file and its name survive a power cut, as far as the storage can.</summary>
      void Sync(string folder, string name);

      void Delete(string folder, string name);

      /// <summary>Gives back the access to every folder that is not in <paramref name="folders"/>.</summary>
      void KeepOnly(IReadOnlySet<string> folders);
   }

   internal enum VaultFolderIssue
   {
      /// <summary>The folder did not do what was asked.</summary>
      Failed = 0,

      /// <summary>The user or the system withdrew the access: the folder must be picked again.</summary>
      AccessLost = 1,

      /// <summary>The folder answers, but the file is not in it.</summary>
      NotFound = 2,
   }

   /// <summary>
   /// What a folder refused. Its message holds neither a name nor an address. An
   /// <see cref="IOException"/>, so that whatever handles a failed file handles it too.
   /// </summary>
   internal sealed class VaultFolderException : IOException
   {
      public VaultFolderException(VaultFolderIssue issue, Exception? innerException = null)
         : base($"The vault folder refused an operation ({issue}).", innerException)
      {
         Issue = issue;
      }

      public VaultFolderException() : this(VaultFolderIssue.Failed) { }
      public VaultFolderException(string message) : base(message) { }
      public VaultFolderException(string message, Exception innerException) : base(message, innerException) { }

      public VaultFolderIssue Issue { get; }
   }
}

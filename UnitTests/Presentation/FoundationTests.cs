using System.Diagnostics;
using System.Globalization;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class FoundationTests
   {
      [TestCleanup]
      public void Cleanup() => AppServices.Reset();

      [TestMethod]
      /*
       * While an execution is pending the command reports CanExecute = false
       * (re-entrancy guard), raising CanExecuteChanged on start and on end.
      */
      public async Task Case01_AsyncRelayCommand_BlocksReentrancyWhileRunning()
      {
         TaskCompletionSource gate = new();
         int runs = 0;
         int changes = 0;
         AsyncRelayCommand command = new(async () =>
         {
            runs++;
            await gate.Task.ConfigureAwait(false);
         });
         command.CanExecuteChanged += (_, _) => changes++;

         Task first = command.ExecuteAsync(null);
         _ = command.IsRunning.Should().BeTrue();
         _ = command.CanExecute(null).Should().BeFalse();

         await command.ExecuteAsync(null);
         _ = runs.Should().Be(1);

         gate.SetResult();
         await first;

         _ = command.IsRunning.Should().BeFalse();
         _ = command.CanExecute(null).Should().BeTrue();
         _ = changes.Should().Be(2);
      }

      [TestMethod]
      /*
       * The predicate is honoured, and a failing execution still releases the
       * running flag so the command can be retried.
      */
      public async Task Case02_AsyncRelayCommand_PredicateAndFailureRelease()
      {
         bool allowed = false;
         AsyncRelayCommand command = new(() => throw new InvalidOperationException("boom"), () => allowed);

         _ = command.CanExecute(null).Should().BeFalse();
         await command.ExecuteAsync(null);

         allowed = true;
         Func<Task> run = () => command.ExecuteAsync(null);
         _ = await run.Should().ThrowAsync<InvalidOperationException>();
         _ = command.IsRunning.Should().BeFalse();
         _ = command.CanExecute(null).Should().BeTrue();
      }

      [TestMethod]
      public void Case03_RelayCommand_NotifiesExplicitly()
      {
         int changes = 0;
         RelayCommand first = new(() => { });
         RelayCommand second = new(() => { }, () => false);
         first.CanExecuteChanged += (_, _) => changes++;
         second.CanExecuteChanged += (_, _) => changes++;

         RelayCommand.NotifyCanExecuteChanged(first, second);

         _ = changes.Should().Be(2);
         _ = second.CanExecute(null).Should().BeFalse();
      }

      [TestMethod]
      public void Case04_AssemblyAppInfo_BuildsTitleFromNameAndVersion()
      {
         AssemblyAppInfo info = new(typeof(AppServices).Assembly);

         _ = info.Name.Should().Be("Upsilon.Apps.Passkey.GUI.Presentation");
         _ = info.Version.Should().MatchRegex(@"^\d+\.\d+\.\d+$");
         _ = info.Title.Should().Be($"{info.Name} v{info.Version}");
      }

      [TestMethod]
      /*
       * The log writes a daily file in the given directory and never throws.
      */
      public void Case05_TraceFileAppLog_WritesDailyFile()
      {
         string directory = Path.Join(Path.GetTempPath(), $"pk-log-{Guid.NewGuid():N}");
         try
         {
            using (TraceFileAppLog log = new(directory))
            {
               log.Info("info line");
               log.Warn("warn line");
               log.Error("error line");
            }

            string file = Directory.GetFiles(directory, "app-*.log").Single();
            string content = File.ReadAllText(file);
            _ = content.Should().Contain("info line").And.Contain("warn line").And.Contain("error line");
         }
         finally
         {
            if (Directory.Exists(directory))
            {
               Directory.Delete(directory, recursive: true);
            }
         }
      }

      [TestMethod]
      /*
       * A teardown runs its steps in order, and a step that fails skips no other.
       * The first failure is thrown once all of them ran; each later one is logged,
       * without its message.
      */
      public void Case06_Teardown_RunsEveryStep_ThrowsTheFirstFailure_LogsTheOthers()
      {
         RecordingLog log = new();
         AppServices.Log = log;
         List<int> ran = [];

         Teardown.RunAll();
         Teardown.RunAll(() => ran.Add(1), () => ran.Add(2));

         _ = ran.Should().Equal(1, 2);

         ran.Clear();
         Action failing = () => Teardown.RunAll(
            () => fail(1),
            () => ran.Add(2),
            () => fail(3),
            () => ran.Add(4),
            () => fail(5));

         _ = failing.Should().Throw<InvalidOperationException>().WithMessage("secret 1");
         _ = ran.Should().Equal(1, 2, 3, 4, 5);
         _ = log.Messages.Should().HaveCount(2).And.OnlyContain(
            m => m.StartsWith("ERROR Another teardown step failed: InvalidOperationException", StringComparison.Ordinal)
               && !m.Contains("secret", StringComparison.Ordinal));

         void fail(int step)
         {
            ran.Add(step);
            throw new InvalidOperationException($"secret {step}");
         }
      }

      [TestMethod]
      /*
       * An error nobody expected is logged with its type, its code and where it comes from, its
       * causes too. A message can name a file, a folder or a user: none is written.
      */
      public void Case07_TraceForLog_HasTypesCodesAndStacks_NoMessage()
      {
         string trace = string.Empty;
         try
         {
            wrap();
         }
         catch (InvalidOperationException ex)
         {
            trace = ErrorText.TraceForLog(ex);
         }

         string[] lines = trace.Split(Environment.NewLine);
         int cause = Array.IndexOf(lines, "FileNotFoundException (0x80070002)");
         _ = lines[0].Should().Be("InvalidOperationException (0x80131509)");
         _ = lines[1].Should().Contain(nameof(wrap));
         _ = cause.Should().BeGreaterThan(1);
         _ = lines[cause + 1].Should().Contain(nameof(open));
         _ = trace.Should().NotContain("secret");

         static void wrap()
         {
            try
            {
               open();
            }
            catch (FileNotFoundException ex)
            {
               throw new InvalidOperationException("secret user", ex);
            }
         }

         static void open() => throw new FileNotFoundException("secret file");
      }

      [TestMethod]
      /*
       * The stack of a Java exception holds its message: only the calls are logged, none here.
       * An error with several causes logs each of them.
      */
      public void Case08_TraceForLog_KeepsNoStackText_AndEveryCause()
      {
         AggregateException several = new(
            "secret",
            new TalkativeException(),
            new FileNotFoundException("secret file", new TimeoutException("secret")));

         string trace = ErrorText.TraceForLog(several);

         _ = trace.Split(Environment.NewLine).Should().Equal(
            "AggregateException (0x80131500)",
            "TalkativeException (0x80131500)",
            "FileNotFoundException (0x80070002)",
            "TimeoutException (0x80131505)");
      }

      [TestMethod]
      /*
       * A full disk loses the lines, and nothing else: what is logged is often a failure, whose
       * handling has to go on. The log writes again once there is room.
      */
      public void Case09_TraceFileAppLog_ThatCannotWrite_ThrowsNothing()
      {
         using FullDiskListener disk = new() { IsFull = true };
         TraceFileAppLog log = new(disk);
         Action write = () =>
         {
            log.Info("info line");
            log.Warn("warn line");
            log.Error("error line");
         };

         _ = write.Should().NotThrow();
         _ = disk.Lines.Should().BeEmpty();

         disk.IsFull = false;
         log.Info("room again");
         _ = disk.Lines.Should().ContainSingle().Which.Should().EndWith("room again");

         disk.IsFull = true;
         _ = log.Invoking(static x => x.Dispose()).Should().NotThrow();
      }

      [TestMethod]
      /*
       * The name of its folder is taken by a file: the app still starts, and that file is left alone.
      */
      public void Case10_TraceFileAppLog_WithoutItsFolder_ThrowsNothing()
      {
         string taken = Path.Join(Path.GetTempPath(), $"pk-log-{Guid.NewGuid():N}");
         File.WriteAllText(taken, string.Empty);
         try
         {
            using TraceFileAppLog log = new(taken);

            _ = log.Invoking(static x => x.Error("error line")).Should().NotThrow();
            _ = File.ReadAllText(taken).Should().BeEmpty();
         }
         finally
         {
            File.Delete(taken);
         }
      }

      [TestMethod]
      /*
       * Errors that never stop do not fill the disk: the file says that it is full, then takes
       * nothing more. What it had before this start counts too.
      */
      [DataRow(0)]
      [DataRow(TraceFileAppLog.MaxLength - 1000)]
      [DataRow(TraceFileAppLog.MaxLength + 1)]
      public void Case11_TraceFileAppLog_HasAMaximumLength(int lengthBefore)
      {
         string directory = Path.Join(Path.GetTempPath(), $"pk-log-{Guid.NewGuid():N}");
         _ = Directory.CreateDirectory(directory);
         string file = Path.Join(directory, _logName(DateTime.Now));
         File.WriteAllText(file, new string('.', lengthBefore));
         try
         {
            using (TraceFileAppLog log = new(directory))
            {
               string error = new('x', 100_000);
               for (int i = 0; i < 100; i++)
               {
                  log.Error(error);
               }
            }

            string content = File.ReadAllText(file);
            _ = content.Length.Should().BeInRange(lengthBefore, Math.Max(lengthBefore, TraceFileAppLog.MaxLength) + 5_000);
            _ = content.Split("This file is full").Should().HaveCount(lengthBefore > TraceFileAppLog.MaxLength ? 1 : 2);
         }
         finally
         {
            Directory.Delete(directory, recursive: true);
         }
      }

      [TestMethod]
      /*
       * The files of the last days stay, the older ones go, whatever their dates say. Nothing that
       * the log did not write goes with them.
      */
      public void Case12_TraceFileAppLog_KeepsTheLastDays()
      {
         string directory = Path.Join(Path.GetTempPath(), $"pk-log-{Guid.NewGuid():N}");
         _ = Directory.CreateDirectory(directory);
         DateTime today = DateTime.Now;
         string oldest = _logName(today.AddDays(-TraceFileAppLog.KeptDays));
         string tooOld = _logName(today.AddDays(-TraceFileAppLog.KeptDays - 1));
         string guid = Guid.NewGuid().ToString();
         string[] kept = [oldest, guid + oldest, $"my-{tooOld}", $"{tooOld}.txt", "app-notes.log", "config.json"];
         try
         {
            foreach (string name in kept.Concat([tooOld, guid + tooOld, "app-20200101.log"]))
            {
               File.WriteAllText(Path.Join(directory, name), string.Empty);
            }

            File.SetLastWriteTime(Path.Join(directory, oldest), today.AddYears(-1));

            using (TraceFileAppLog log = new(directory))
            {
               log.Info("info line");
            }

            _ = Directory.GetFiles(directory).Select(Path.GetFileName).Should().BeEquivalentTo([.. kept, _logName(today)]);
         }
         finally
         {
            Directory.Delete(directory, recursive: true);
         }
      }

      [TestMethod]
      /*
       * Another program writes in the file of the day: .NET takes another name, which the deletion
       * of the old files has to know.
      */
      public void Case13_TraceFileAppLog_WhoseFileIsInUse_WritesInOneOfItsOwn()
      {
         string directory = Path.Join(Path.GetTempPath(), $"pk-log-{Guid.NewGuid():N}");
         _ = Directory.CreateDirectory(directory);
         string today = _logName(DateTime.Now);
         try
         {
            using (new FileStream(Path.Join(directory, today), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (TraceFileAppLog log = new(directory))
            {
               log.Info("info line");
            }

            string other = Directory.GetFiles(directory).Select(Path.GetFileName).Single(name => name != today)!;
            _ = other.Should().EndWith(today);
            _ = Guid.TryParseExact(other[..^today.Length], "D", out _).Should().BeTrue();
            _ = File.ReadAllText(Path.Join(directory, other)).Should().Contain("info line");
         }
         finally
         {
            Directory.Delete(directory, recursive: true);
         }
      }

      private static string _logName(DateTime day) => $"app-{day.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log";

      private sealed class TalkativeException : Exception
      {
         public override string? StackTrace => "secret";
      }

      private sealed class FullDiskListener : TraceListener
      {
         public bool IsFull { get; set; }

         public List<string> Lines { get; } = [];

         public override void Write(string? message) => _check();

         public override void WriteLine(string? message)
         {
            _check();
            Lines.Add(message ?? string.Empty);
         }

         public override void Close() => _check();

         private void _check()
         {
            if (IsFull)
            {
               throw new IOException("No space left on device");
            }
         }
      }
   }
}

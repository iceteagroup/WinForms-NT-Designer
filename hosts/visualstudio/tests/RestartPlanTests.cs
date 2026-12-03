// RestartPlan: which servers a configuration change restarts and which designers follow. The cases are those
// an independent found missing: a server still starting, a designer whose page is not ready.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    [Collection("stand-in")]
    public sealed class RestartPlanTests
    {
        private sealed class Designer
        {
            public Designer(string name, string? project)
            {
                Name = name;
                Project = project;
            }

            public string Name { get; }

            public string? Project { get; }

            public override string ToString() => Name;
        }

        // A server started in a configuration, with the other start options at their defaults (the options' own
        // restarts are in StartOptionsTests).
        private static KeyValuePair<string, StartOptions> Pair(string project, string configuration) => new KeyValuePair<string, StartOptions>(project, new StartOptions(configuration));

        [Fact]
        public void Servers_RestartsThoseWhoseProjectIsInAnotherConfiguration()
        {
            Dictionary<string, string> active = new Dictionary<string, string>
            {
                [@"C:\s\A\A.csproj"] = "Release",
                [@"C:\s\B\B.csproj"] = "Debug",
                [@"C:\s\C\C.csproj"] = "release",
            };
            KeyValuePair<string, StartOptions>[] servers = { Pair(@"C:\s\A\A.csproj", "Debug"), Pair(@"C:\s\B\B.csproj", "Debug"), Pair(@"C:\s\C\C.csproj", "Release") };

            // B is unchanged; C differs only in case, which is the same configuration.
            Assert.Equal(new[] { Pair(@"C:\s\A\A.csproj", "Release") }, RestartPlan.Servers(servers, project => new StartOptions(active[project])));
            Assert.Empty(RestartPlan.Servers(Array.Empty<KeyValuePair<string, StartOptions>>(), project => new StartOptions(active[project])));
        }

        [Fact]
        public void Servers_AsksForAConfigurationOneServerAtATime()
        {
            // The host restarts a server before it reads the next project's configuration (reading one may log).
            List<string> events = new List<string>();
            KeyValuePair<string, StartOptions>[] servers = { Pair("A", "Debug"), Pair("B", "Debug") };

            foreach (KeyValuePair<string, StartOptions> restart in RestartPlan.Servers(servers, project => { events.Add("read " + project); return new StartOptions("Release"); }))
            {
                events.Add("restart " + restart.Key + " in " + restart.Value.Configuration);
            }

            Assert.Equal(new[] { "read A", "restart A in Release", "read B", "restart B in Release" }, events);
        }

        [Fact]
        public async Task Servers_IncludesAServerStillStarting()
        {
            // a review: the restart missed servers still starting. ServerManager.Started lists them, so the plan
            // restarts them.
            using (StandIn standIn = new StandIn())
            {
                string starting = standIn.Project("hang");
                string running = standIn.Project("listen");
                string failed = standIn.Project("exit-early");
                ServerManager manager = standIn.Manager(startTimeoutSeconds: 120);
                Task<RunningServer> hung = manager.GetAsync(starting, "Debug");
                await manager.GetAsync(running, "Debug");
                await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetAsync(failed, "Debug"));
                Assert.False(hung.IsCompleted);

                List<KeyValuePair<string, StartOptions>> restarts = RestartPlan.Servers(manager.Started(), _ => new StartOptions("Release")).OrderBy(r => r.Key).ToList();

                // The one that failed has nothing to restart: its next use starts it in the configuration of then.
                Assert.Equal(new[] { Pair(starting, "Release"), Pair(running, "Release") }.OrderBy(r => r.Key), restarts);
            }
        }

        [Theory]
        [InlineData(0x00010000u, 1, 0, true)] // SBF_OPERATION_BUILD, succeeded
        [InlineData(0x00010000u | 0x2u, 1, 0, true)] // with a suppress flag
        [InlineData(0x00010000u | 0x00400000u, 1, 0, true)] // a rebuild (build with force update)
        [InlineData(0x00010000u, 0, 0, false)] // failed
        [InlineData(0x00010000u, 1, 1, false)] // cancelled
        [InlineData(0x00100000u, 1, 0, false)] // SBF_OPERATION_CLEAN
        [InlineData(0x00020000u, 1, 0, false)] // SBF_OPERATION_DEPLOY alone
        [InlineData(0u, 1, 0, false)]
        public void BuiltSuccessfully_IsABuildThatSucceededAndWasNotCancelled(uint action, int succeeded, int cancelled, bool built)
            => Assert.Equal(built, RestartPlan.BuiltSuccessfully(action, succeeded, cancelled));

        [Fact]
        public void BuiltDesigners_AreThoseWithoutABuildWhoseOwnProjectWasBuilt()
        {
            // a successful build of another project, or of a solution in which this project failed,
            // reloads nothing.
            Designer notBuilt = new Designer("not built", @"C:\s\A\A.csproj");
            Designer notBuiltToo = new Designer("not built, another form", @"c:\S\a\a.csproj");
            Designer built = new Designer("has a build", @"C:\s\A\A.csproj");
            Designer otherProject = new Designer("not built, project not in the build", @"C:\s\B\B.csproj");
            Designer none = new Designer("no project", null);
            List<Designer> open = new List<Designer> { notBuilt, built, otherProject, none, notBuiltToo };
            Func<Designer, bool> hasNoBuild = d => d != built;

            Assert.Equal(new[] { notBuilt, notBuiltToo }, RestartPlan.BuiltDesigners(open, d => d.Project, hasNoBuild, new[] { @"C:\s\A\A.csproj", @"C:\s\C\C.csproj" }));
            Assert.Empty(RestartPlan.BuiltDesigners(open, d => d.Project, hasNoBuild, new[] { @"C:\s\C\C.csproj" }));
            Assert.Empty(RestartPlan.BuiltDesigners(open, d => d.Project, hasNoBuild, new string[0]));
            Assert.Equal(5, open.Count);
        }

        [Fact]
        public void Designers_AreEveryOpenOneOfTheProject_ReadyOrNot()
        {
            Designer ready = new Designer("ready", @"C:\s\A\A.csproj");
            Designer notReady = new Designer("not ready", @"c:\S\a\a.csproj");
            Designer other = new Designer("other project", @"C:\s\B\B.csproj");
            Designer none = new Designer("no project", null);
            List<Designer> open = new List<Designer> { ready, other, notReady, none };

            // a review: a designer whose page is not ready yet reloads too (the list is the open ones, not the
            // ready ones), and a project's path compares without case.
            Assert.Equal(new[] { ready, notReady }, RestartPlan.Designers(open, d => d.Project, @"C:\s\A\A.csproj"));
            Assert.Empty(RestartPlan.Designers(open, d => d.Project, @"C:\s\C\C.csproj"));
            Assert.Equal(4, open.Count);
        }

        [Fact]
        public void Reloading_TakesTheDesignerOutOfTheReadyOnes_AndPassesOnTheActiveOne()
        {
            Designer a = new Designer("a", "P");
            Designer b = new Designer("b", "P");
            Designer c = new Designer("c", "Q");
            List<Designer> ready = new List<Designer> { c, a, b };

            // Not the active one: the active one stays.
            Assert.Same(b, RestartPlan.Reloading(ready, b, a));
            Assert.Equal(new[] { c, b }, ready);

            // The active one: the last of the ready ones left takes its place.
            Assert.Same(c, RestartPlan.Reloading(ready, b, b));
            Assert.Equal(new[] { c }, ready);

            // The last one: no designer is active.
            Assert.Null(RestartPlan.Reloading(ready, c, c));
            Assert.Empty(ready);
        }

        [Fact]
        public void Reloading_ADesignerThatWasNotReady_ChangesNothing()
        {
            Designer active = new Designer("active", "Q");
            Designer notReady = new Designer("not ready", "P");
            List<Designer> ready = new List<Designer> { active };

            Assert.Same(active, RestartPlan.Reloading(ready, active, notReady));
            Assert.Equal(new[] { active }, ready);
            Assert.Null(RestartPlan.Reloading(new List<Designer>(), null, notReady));
        }
    }
}

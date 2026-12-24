using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectA.Web.Controllers;
using ProjectA.Data.Repositories.InMemory;
using ProjectA.Web.HealthChecks;
using ProjectA.Services.Implementations;

namespace ProjectA.Web.Tests
{
    public static class TestRunner
    {
        public static void RunAllTests()
        {
            Console.WriteLine("========================================");
            Console.WriteLine("🐍 RUNNING PÜSKÜL PYTHON ACADEMY TESTS");
            Console.WriteLine("========================================");

            int passed = 0;
            int failed = 0;

            void Assert(bool condition, string testName)
            {
                if (condition)
                {
                    Console.WriteLine($"[PASS] {testName}");
                    passed++;
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[FAIL] {testName}");
                    Console.ResetColor();
                    failed++;
                }
            }

            void RunSection(string sectionName, Action body)
            {
                try
                {
                    body();
                }
                catch (Exception ex)
                {
                    Assert(false, $"Unhandled exception in {sectionName}: {ex.GetType().Name} - {ex.Message}");
                }
            }

            // Test 1: PythonTaskRepository integrity (6 if-only 5-8th grade tasks)
            var repo = new InMemoryPythonTaskRepository();
            RunSection("RepositoryIntegrity", () =>
            {
            var allTasks = repo.GetAllTasks();
            Assert(allTasks.Count == 6, "PythonTaskRepository contains exactly 6 tasks");
            Assert(repo.GetTotalTaskCount() == 6, "GetTotalTaskCount returns 6");
            Assert(repo.GetTasksByChapter(1).Count == 4, "Chapter 1 contains 4 learning tasks");
            Assert(repo.GetTasksByChapter(2).Count == 2, "Chapter 2 contains 2 evaluation tasks");

            for (int id = 1; id <= 6; id++)
            {
                var task = repo.GetTaskById(id);
                Assert(task != null, $"Python Task {id} exists");
                if (task != null)
                {
                    int expectedChapter = id <= 4 ? 1 : 2;
                    Assert(task.ChapterId == expectedChapter, $"Task {id} belongs to Chapter {expectedChapter}");
                    Assert(!string.IsNullOrWhiteSpace(task.Title), $"Task {id} has Title");
                    Assert(!string.IsNullOrWhiteSpace(task.Concept), $"Task {id} has Concept");
                    Assert(!string.IsNullOrWhiteSpace(task.Instruction), $"Task {id} has Instruction");
                    Assert(string.IsNullOrEmpty(task.Hint), $"Task {id} has no Hint (Pure Exam Mode)");
                    Assert(task.PreviousId == (id > 1 ? id - 1 : 0), $"Task {id} PreviousId is valid");
                    Assert(task.NextId == (id < 6 ? id + 1 : 0), $"Task {id} NextId is valid");
                    Assert(!string.IsNullOrWhiteSpace(task.Slug) && Regex.IsMatch(task.Slug, @"^[a-z0-9-]+$"), $"Task {id} has valid URL slug");
                }
            }

            Assert(allTasks.Select(t => t.Slug).Distinct().Count() == 6, "All 6 tasks have unique slugs");
            Assert(repo.GetTaskById(0) == null, "GetTaskById(0) returns null");
            Assert(repo.GetTaskById(7) == null, "GetTaskById(7) returns null");
            Assert(repo.GetTaskBySlug("sadece-if")?.Id == 1, "GetTaskBySlug('sadece-if') resolves Task 1");
            Assert(repo.GetTaskBySlug("olmayan-gorev") == null, "GetTaskBySlug rejects unknown slug");

            // Test 2: CurriculumService, Controllers & HealthCheck (Strict N-Tier: Presentation -> Services -> Data -> Domain)
            var curriculumService = new CurriculumService(repo);
            Assert(curriculumService.GetTotalTaskCount() == 6, "CurriculumService.GetTotalTaskCount returns 6");
            Assert(curriculumService.GetTasksByChapter(99).Count == 0, "CurriculumService rejects invalid chapter id");

            var homeController = new HomeController(NullLogger<HomeController>.Instance, curriculumService);
            Assert(homeController.Index() is ViewResult, "HomeController.Index returns ViewResult");
            Assert(homeController.Privacy() is ViewResult, "HomeController.Privacy returns ViewResult");

            var academyController = new AcademyController(curriculumService);
            Assert(academyController.Index() is ViewResult, "AcademyController.Index returns ViewResult");
            Assert(academyController.Task("sadece-if") is ViewResult, "AcademyController.Task('sadece-if') returns ViewResult");
            Assert(academyController.Task("5") is RedirectToActionResult, "AcademyController.Task('5') blocks numeric ID parameter");
            Assert(academyController.Task("karma-degerlendirme-1") is RedirectToActionResult, "AcademyController.Task('karma-degerlendirme-1') blocks skipping ahead to locked Task 5");
            Assert(academyController.Task("karma-degerlendirme-2") is RedirectToActionResult, "AcademyController.Task('karma-degerlendirme-2') blocks skipping ahead to locked Task 6");
            Assert(academyController.Task("gecersiz-slug") is RedirectToActionResult, "AcademyController.Task('gecersiz-slug') redirects cleanly");

            var healthCheck = new CurriculumHealthCheck(curriculumService);
            var healthResult = healthCheck.CheckHealthAsync(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext()).GetAwaiter().GetResult();
            Assert(healthResult.Status == Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy, "CurriculumHealthCheck reports Healthy");

            // Test 3: Static Assets, Views & Multi-Project N-Tier Structure Contracts
            string cwd = Directory.GetCurrentDirectory();
            string webRoot = Directory.Exists(Path.Combine(cwd, "Views"))
                ? cwd
                : Path.Combine(cwd, "src", "ProjectA.Web");
            string solutionRoot = Directory.Exists(Path.Combine(cwd, "src"))
                ? cwd
                : Path.GetFullPath(Path.Combine(cwd, "..", ".."));
            string wwwroot = Path.Combine(webRoot, "wwwroot");
            string viewsDir = Path.Combine(webRoot, "Views");
            string pyDir = Path.Combine(wwwroot, "js", "python-academy");

            Assert(File.Exists(Path.Combine(viewsDir, "Home", "Index.cshtml")), "Views/Home/Index.cshtml exists");
            Assert(File.Exists(Path.Combine(viewsDir, "Home", "Privacy.cshtml")), "Views/Home/Privacy.cshtml exists");
            Assert(File.Exists(Path.Combine(viewsDir, "Shared", "_Layout.cshtml")), "Views/Shared/_Layout.cshtml exists");
            Assert(File.Exists(Path.Combine(viewsDir, "Academy", "Index.cshtml")), "Views/Academy/Index.cshtml exists");
            Assert(File.Exists(Path.Combine(viewsDir, "Academy", "Task.cshtml")), "Views/Academy/Task.cshtml exists");

            Assert(!Directory.Exists(Path.Combine(viewsDir, "Chapter")), "Legacy Views/Chapter removed");
            Assert(!Directory.Exists(Path.Combine(viewsDir, "Task")), "Legacy Views/Task removed");
            Assert(!Directory.Exists(Path.Combine(viewsDir, "Workshop")), "Legacy Views/Workshop removed");
            Assert(File.Exists(Path.Combine(solutionRoot, "src", "ProjectA.Domain", "ProjectA.Domain.csproj")), "ProjectA.Domain.csproj exists");
            Assert(File.Exists(Path.Combine(solutionRoot, "src", "ProjectA.Data", "ProjectA.Data.csproj")), "ProjectA.Data.csproj exists");
            Assert(File.Exists(Path.Combine(solutionRoot, "src", "ProjectA.Services", "ProjectA.Services.csproj")), "ProjectA.Services.csproj exists");
            Assert(File.Exists(Path.Combine(solutionRoot, "src", "ProjectA.Web", "ProjectA.Web.csproj")), "ProjectA.Web.csproj exists");
            Assert(File.Exists(Path.Combine(solutionRoot, "src", "ProjectA.Domain", "Entities", "PythonTask.cs")), "ProjectA.Domain/Entities/PythonTask.cs exists");
            Assert(File.Exists(Path.Combine(solutionRoot, "src", "ProjectA.Services", "Implementations", "CurriculumService.cs")), "ProjectA.Services/Implementations/CurriculumService.cs exists");

            string pyRunnerJs = Path.Combine(pyDir, "python-ast-runner.js");
            string pyEditorJs = Path.Combine(pyDir, "python-slot-editor.js");
            string pyControllerJs = Path.Combine(pyDir, "python-academy-controller.js");
            string progressJs = Path.Combine(wwwroot, "js", "progress-manager.js");
            string siteCss = Path.Combine(wwwroot, "css", "site.css");
            string pyCss = Path.Combine(wwwroot, "css", "python-academy.css");

            Assert(File.Exists(Path.Combine(pyDir, "levels-ch1.js")), "levels-ch1.js exists");
            Assert(File.Exists(pyRunnerJs), "python-ast-runner.js exists");
            Assert(File.Exists(pyEditorJs), "python-slot-editor.js exists");
            Assert(File.Exists(pyControllerJs), "python-academy-controller.js exists");
            Assert(File.Exists(progressJs), "progress-manager.js exists");
            Assert(File.Exists(siteCss), "site.css exists");
            Assert(File.Exists(pyCss), "python-academy.css exists");

            if (File.Exists(pyRunnerJs))
            {
                string runnerContent = File.ReadAllText(pyRunnerJs);
                Assert(!runnerContent.Contains("eval("), "python-ast-runner.js does not use eval()");
                Assert(runnerContent.Contains("parsePythonLines"), "python-ast-runner.js implements safe parser");
                Assert(runnerContent.Contains("parseBooleanCondition"), "python-ast-runner.js exports parseBooleanCondition");
            }

            string taskViewPath = Path.Combine(webRoot, "Views", "Academy", "Task.cshtml");
            if (File.Exists(taskViewPath))
            {
                string taskViewContent = File.ReadAllText(taskViewPath);
                Assert(!taskViewContent.Contains("hintToggleBtn"), "Task.cshtml removes Hint button (Pure Exam Mode)");
                Assert(!taskViewContent.Contains("pyVarWatcher"), "Task.cshtml has no variable watcher (Variable-Free Mode)");
                Assert(taskViewContent.Contains("id=\"pyTaskInstruction\"") && taskViewContent.Contains("@Model.Instruction"), "Task.cshtml renders @Model.Instruction in #pyTaskInstruction");
                Assert(taskViewContent.Contains("path-fork-engine.js"), "Task.cshtml loads path-fork-engine.js");
                Assert(!taskViewContent.Contains("python-compare-editor.js"), "Task.cshtml does not load removed python-compare-editor.js");
                Assert(!taskViewContent.Contains("coord-world-engine.js"), "Task.cshtml does not load coord-world-engine.js");
            }

            // Test 3b: Path-Fork Curriculum, SW & Guardrail Contracts
            string pathForkJs = Path.Combine(pyDir, "path-fork-engine.js");
            string ch1Js = Path.Combine(pyDir, "levels-ch1.js");
            string swJs = Path.Combine(wwwroot, "sw.js");

            Assert(File.Exists(pathForkJs), "path-fork-engine.js exists");

            if (File.Exists(swJs))
            {
                string swContent = File.ReadAllText(swJs);
                Assert(swContent.Contains("path-fork-engine.js"), "sw.js precaches path-fork-engine.js");
                Assert(!swContent.Contains("python-compare-editor.js"), "sw.js does not precache removed python-compare-editor.js");
                Assert(!swContent.Contains("coord-world-engine.js"), "sw.js does not precache coord-world-engine.js");
            }

            if (File.Exists(ch1Js))
            {
                string ch1Content = File.ReadAllText(ch1Js);
                Assert(Regex.Matches(ch1Content, @"scene:\s*'pathfork'").Count == 6, "levels-ch1.js has all 6 tasks on scene: 'pathfork'");
                Assert(Regex.Matches(ch1Content, @"mode:\s*'predict'").Count == 6, "levels-ch1.js has all 6 tasks in mode: 'predict'");
                Assert(!Regex.IsMatch(ch1Content, @"\b(x_git|y_git|coord)\b", RegexOptions.IgnoreCase), "levels-ch1.js contains zero coordinate terms (x_git/y_git/coord)");

                var ch1Literals = Regex.Matches(ch1Content, @"'([^']*)'")
                    .Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .ToList();
                bool hasForbiddenAndOr = ch1Literals.Any(s => Regex.IsMatch(s, @"\b(and|or)\b"));
                bool hasForbiddenAssign = ch1Literals.Any(s => Regex.IsMatch(s, @"(\+=|-=|\*=|\/=|:=)|(?<![=!<>])=(?!=)"));
                Assert(!hasForbiddenAndOr, "levels-ch1.js contains zero 'and'/'or' keywords");
                Assert(!hasForbiddenAssign, "levels-ch1.js contains zero variable assignment '='");
            }

            if (File.Exists(pyRunnerJs))
            {
                string runnerContent = File.ReadAllText(pyRunnerJs);
                Assert(runnerContent.Contains("sola_git()") && runnerContent.Contains("saga_git()") && runnerContent.Contains("duz_git()"), "python-ast-runner.js supports sola_git(), saga_git(), duz_git()");
                Assert(runnerContent.Contains("checkForbiddenSyntax") && runnerContent.Contains(@"\b(and|or)\b"), "python-ast-runner.js rejects and/or/assignment '='");
            }

            foreach (var task in allTasks)
            {
                string combined = $"{task.Title} {task.Concept} {task.Instruction}";
                bool hasCoord = Regex.IsMatch(combined, @"\b(coord|x_git|y_git)\b|koordinat|x\s*ekseni|y\s*ekseni|\(\s*x\s*,\s*y\s*\)", RegexOptions.IgnoreCase);
                Assert(!string.IsNullOrWhiteSpace(task.Instruction) && !hasCoord, $"Repository Task {task.Id} has non-empty Instruction with zero coordinate terms");
            }

            Assert(File.Exists(Path.Combine(solutionRoot, "tests", "verify-python-questions.mjs")), "tests/verify-python-questions.mjs exists");
            Assert(File.Exists(Path.Combine(solutionRoot, "docs", "ORNEK_SORULAR.md")), "docs/ORNEK_SORULAR.md exists");

            // Test 3c: Lua + LÖVE2D Engine & WebAssembly Stage Contracts
            string loveSrcDir = Path.Combine(solutionRoot, "game", "love");
            string webLoveDir = Path.Combine(wwwroot, "love");
            Assert(File.Exists(Path.Combine(loveSrcDir, "main.lua")), "game/love/main.lua exists");
            Assert(File.Exists(Path.Combine(loveSrcDir, "conf.lua")), "game/love/conf.lua exists");
            Assert(File.Exists(Path.Combine(loveSrcDir, "src", "path_fork_state.lua")), "game/love/src/path_fork_state.lua exists");
            Assert(File.Exists(Path.Combine(loveSrcDir, "src", "path_fork_renderer.lua")), "game/love/src/path_fork_renderer.lua exists");
            Assert(File.Exists(Path.Combine(loveSrcDir, "src", "bridge.lua")), "game/love/src/bridge.lua exists");
            Assert(File.Exists(Path.Combine(loveSrcDir, "src", "particle_system.lua")), "game/love/src/particle_system.lua exists");
            Assert(File.Exists(Path.Combine(loveSrcDir, "src", "levels_standalone.lua")), "game/love/src/levels_standalone.lua exists");
            Assert(File.Exists(Path.Combine(pyDir, "love-stage-bridge.js")), "love-stage-bridge.js exists");
            Assert(File.Exists(Path.Combine(webLoveDir, "stage.html")), "wwwroot/love/stage.html exists");
            Assert(File.Exists(Path.Combine(webLoveDir, "love.js")), "wwwroot/love/love.js exists");
            Assert(File.Exists(Path.Combine(webLoveDir, "love.wasm")), "wwwroot/love/love.wasm exists");
            Assert(File.Exists(Path.Combine(webLoveDir, "game.js")), "wwwroot/love/game.js exists");
            Assert(File.Exists(Path.Combine(webLoveDir, "game.data")), "wwwroot/love/game.data exists");
            if (File.Exists(taskViewPath))
            {
                string tv = File.ReadAllText(taskViewPath);
                Assert(tv.Contains("love-stage-bridge.js"), "Task.cshtml loads love-stage-bridge.js");
            }
            if (File.Exists(swJs))
            {
                string swc = File.ReadAllText(swJs);
                Assert(swc.Contains("/love/stage.html") && swc.Contains("/love/stage-boot.js") && swc.Contains("/love/love.wasm") && swc.Contains("/love/game.data"), "sw.js precaches LÖVE2D WASM assets for offline PWA");
                Assert(swc.Contains("love-stage-bridge.js"), "sw.js precaches love-stage-bridge.js");
                Assert(swc.Contains("'/admin'"), "Security P0: sw.js excludes /admin from client cache");
            }
            string secMiddlewarePath = Path.Combine(webRoot, "Middleware", "SecurityHeadersMiddleware.cs");
            if (File.Exists(secMiddlewarePath))
            {
                string secContent = File.ReadAllText(secMiddlewarePath);
                Assert(secContent.Contains("'wasm-unsafe-eval'"), "SecurityHeadersMiddleware allows WebAssembly execution for LÖVE2D");
                Assert(!secContent.Contains("script-src 'self' 'unsafe-inline'"), "Security P1: CSP script-src does not allow unsafe-inline");
            }
            string stageHtmlPath = Path.Combine(webRoot, "wwwroot", "love", "stage.html");
            string stageBootPath = Path.Combine(webRoot, "wwwroot", "love", "stage-boot.js");
            if (File.Exists(stageHtmlPath))
            {
                string sh = File.ReadAllText(stageHtmlPath);
                Assert(!sh.Contains("maximum-scale=1"), "A11y P1: stage.html allows pinch-zoom (no maximum-scale=1)");
                Assert(!sh.Contains("oncontextmenu=") && !sh.Contains("onload="), "Security P1: stage.html has zero inline event handlers");
                Assert(File.Exists(stageBootPath), "Security P1: stage-boot.js extracted from stage.html");
            }
            string adminCtrlPath = Path.Combine(webRoot, "Controllers", "AdminController.cs");
            if (File.Exists(adminCtrlPath))
            {
                string ac = File.ReadAllText(adminCtrlPath);
                Assert(ac.Contains("[Authorize]"), "Security P0: AdminController enforces [Authorize] without public registration");
                Assert(!File.Exists(Path.Combine(webRoot, "Controllers", "TeacherController.cs")), "Legacy TeacherController removed (Admin + Student only)");
            }

            {
                string normalized = ProjectA.Data.Postgres.PostgresConnectionFactory.NormalizeConnectionString(
                    "postgresql://neondb_owner:my%3Apass@ep-cool-123.eu-central-1.aws.neon.tech/neondb?sslmode=require");
                Assert(normalized.Contains("Host=ep-cool-123.eu-central-1.aws.neon.tech", StringComparison.OrdinalIgnoreCase), "PostgresConnectionFactory parses Neon URI host");
                Assert(normalized.Contains("Database=neondb", StringComparison.OrdinalIgnoreCase), "PostgresConnectionFactory parses Neon URI database");
                Assert(normalized.Contains("Username=neondb_owner", StringComparison.OrdinalIgnoreCase), "PostgresConnectionFactory parses Neon URI username");
                Assert(normalized.Contains("SSL Mode=Require", StringComparison.OrdinalIgnoreCase), "PostgresConnectionFactory enforces SSL Mode=Require for Neon");
            }

            if (File.Exists(siteCss))
            {
                string cssContent = File.ReadAllText(siteCss);
                Assert(cssContent.Contains("position: fixed") && cssContent.Contains("inset: 0") && cssContent.Contains("z-index: 1000"), "celebration-overlay is fixed full-screen layer");
                Assert(cssContent.Contains("100dvh"), "site.css supports 100dvh");
            }
            });

            // Test 4: Multi-Layered Teacher & Classroom LMS End-to-End Tests
            RunSection("LmsTests", () => LmsTests.Run(Assert));

            Console.WriteLine("========================================");
            Console.WriteLine($"TOTAL TESTS: {passed + failed} | PASSED: {passed} | FAILED: {failed}");
            Console.WriteLine("========================================");

            if (failed > 0)
            {
                Environment.Exit(1);
            }
        }
    }
}

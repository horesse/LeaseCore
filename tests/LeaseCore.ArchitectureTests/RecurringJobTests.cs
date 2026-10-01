using System.Reflection;
using LeaseCore.Api;
using LeaseCore.Infrastructure.Jobs;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// Background jobs are cron schedules of Wolverine messages (docs/jobs.md). A message with no handler would be scheduled,
/// delivered and dropped every time without a word, so every declared job must have exactly one handler in its module.
/// </summary>
public sealed class RecurringJobTests
{
    private static IReadOnlyList<RecurringJob> Declared => Modules.DeclaredJobs().Jobs;

    [Fact]
    public void Every_job_message_has_one_handler_in_the_module_that_declares_it()
    {
        var problems = Declared
            .Select(job => (job, handlers: job.Message.Assembly.GetTypes()
                .Where(t => t.Name.EndsWith("Handler", StringComparison.Ordinal))
                .Count(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Any(m => m.Name is "Handle" or "HandleAsync" && m.GetParameters().FirstOrDefault()?.ParameterType == job.Message))))
            .Where(x => x.handlers != 1)
            .Select(x => $"{x.job.Name} ({x.job.Message.Name}): {x.handlers} handlers")
            .ToList();

        Assert.True(problems.Count == 0, string.Join(", ", problems));
    }

    [Fact]
    public void Jobs_are_declared_by_modules_and_named_module_job()
    {
        Assert.NotEmpty(Declared);
        Assert.All(Declared, job =>
        {
            Assert.Contains(job.Message.Assembly, Solution.Modules);
            Assert.Matches("^[a-z]+(-[a-z]+)+$", job.Name);
        });
    }
}

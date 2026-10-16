using Aspire.Hosting.Kubernetes;
using Aspire.Hosting.Kubernetes.Resources;
using YamlDotNet.Serialization;

/// <summary>
/// A resource that does its work and exits (the migrator, <c>openfga migrate</c>) as a Kubernetes Job instead of the
/// Deployment Aspire writes, which would restart it forever. A Helm hook: after the first install, when the database is
/// there, and before every upgrade, so the new version's schema is in place before its pods roll out. A failed Job fails
/// the release (docs/kubernetes.md). The compose stand waits for the container's exit by itself (WaitForCompletion).
/// </summary>
internal static class KubernetesJobExtensions
{
    public static IResourceBuilder<T> PublishAsKubernetesJob<T>(this IResourceBuilder<T> builder, int weight = 0)
        where T : IComputeResource
    {
        if (builder.ApplicationBuilder.Configuration["Deploy:Target"] != "kubernetes")
        {
            return builder;
        }

        return builder.PublishAsKubernetesService(service =>
        {
            var template = service.Workload!.PodTemplate;
            template.Spec.RestartPolicy = "Never";
            var job = new KubernetesJob { Spec = { Template = template } };
            job.Metadata.Name = $"{builder.Resource.Name}-job";
            foreach (var (label, value) in service.Workload.Metadata.Labels)
            {
                job.Metadata.Labels[label] = value;
            }

            job.Metadata.Annotations["helm.sh/hook"] = "post-install,pre-upgrade";
            job.Metadata.Annotations["helm.sh/hook-weight"] = weight.ToString(System.Globalization.CultureInfo.InvariantCulture);
            job.Metadata.Annotations["helm.sh/hook-delete-policy"] = "before-hook-creation,hook-succeeded";
            service.Workload = job;

            // Nobody calls a Job: no Service for it.
            service.Service = null;
        });
    }
}

/// <summary>A Kubernetes Job (batch/v1): the pod runs to its end, a failure is retried <see cref="KubernetesJobSpec.BackoffLimit"/> times.</summary>
internal sealed class KubernetesJob() : Workload("batch/v1", "Job")
{
    [YamlMember(Alias = "spec")]
    public KubernetesJobSpec Spec { get; set; } = new();

    public override PodTemplateSpecV1 PodTemplate => Spec.Template;
}

internal sealed class KubernetesJobSpec
{
    [YamlMember(Alias = "backoffLimit")]
    public int BackoffLimit { get; set; } = 6;

    [YamlMember(Alias = "template")]
    public PodTemplateSpecV1 Template { get; set; } = new();
}

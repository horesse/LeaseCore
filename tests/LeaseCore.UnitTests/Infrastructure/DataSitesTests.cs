using LeaseCore.Infrastructure.Tenancy;

namespace LeaseCore.UnitTests.Infrastructure;

/// <summary>The places of a cluster's files and search as the registry and the configuration give them.</summary>
public sealed class DataSitesTests
{
    [Fact]
    public void A_storage_reads_its_endpoint_and_keys_and_shows_only_where_it_is()
    {
        var site = StorageSite.Parse("Endpoint=http://rustfs-2.internal:9000;AccessKey=lc;SecretKey=secret");

        Assert.Equal(new Uri("http://rustfs-2.internal:9000"), site.Endpoint);
        Assert.Equal(("lc", "secret"), (site.AccessKey, site.SecretKey));
        Assert.Equal("rustfs-2.internal:9000", site.Display);
    }

    [Theory]
    [InlineData("Endpoint=http://s3;AccessKey=a")]
    [InlineData("AccessKey=a;SecretKey=b")]
    [InlineData("Endpoint=s3:9000;AccessKey=a;SecretKey=b")]
    [InlineData("Endpoint=ftp://s3;AccessKey=a;SecretKey=b")]
    public void A_storage_without_an_http_endpoint_or_a_key_is_refused(string value) =>
        Assert.Throws<FormatException>(() => StorageSite.Parse(value));

    [Fact]
    public void A_search_shows_its_host_and_port_without_the_password() =>
        Assert.Equal("es-2.internal:9200", DataSites.SearchDisplay("http://elastic:secret@es-2.internal:9200"));

    [Theory]
    [InlineData("es-2:9200")]
    [InlineData("tcp://es-2:9200")]
    public void A_search_that_is_not_an_http_address_is_refused(string value) =>
        Assert.Throws<FormatException>(() => DataSites.ParseSearch(value));

    [Fact]
    public void The_connections_of_a_clusters_places_are_named_after_it() =>
        Assert.Equal(("cluster-second-storage", "cluster-second-search"), (DataSites.StorageConnectionName("second"), DataSites.SearchConnectionName("second")));
}

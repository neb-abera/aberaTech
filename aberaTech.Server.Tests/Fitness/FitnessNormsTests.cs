using aberaTech.Fitness.Domain;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

public class FitnessNormsTests
{
    [Fact]
    public void A_value_on_a_column_reads_that_percentile()
    {
        // FRIEND 2015 Table 3, men 30 to 39: 50th 42.4, 90th 56.5.
        Assert.Equal(50, FitnessNorms.PercentileOf(42.4, 35)!.Value, 6);
        Assert.Equal(90, FitnessNorms.PercentileOf(56.5, 35)!.Value, 6);
    }

    [Fact]
    public void Past_either_end_of_the_table_says_so()
    {
        Assert.Equal("below the 5th percentile", FitnessNorms.Describe(20, 35));
        Assert.Equal("above the 95th percentile", FitnessNorms.Describe(67.5, 35));
        Assert.Equal("about the 50th percentile", FitnessNorms.Describe(42.4, 35));
    }
}

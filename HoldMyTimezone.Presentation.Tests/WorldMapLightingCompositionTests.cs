// SPDX-License-Identifier: MIT
using System;
using System.Threading;
using Xunit;

namespace HoldMyTimezone.Presentation.Tests;

/// <summary>Checks the pixel composition used by the world map.</summary>
public sealed class WorldMapLightingCompositionTests
{
    /// <summary>Preserves the source color at solar noon and midnight.</summary>
    [Theory]
    [InlineData(0, 50)]
    [InlineData(180, 20)]
    public void EquatorUsesTheExpectedDayOrNightTexture(double sunLongitude, byte expected)
    {
        byte[] day = [50, 50, 50, 0];
        byte[] night = [20, 20, 20, 0];
        var destination = new byte[4];

        WorldMapLightingProjection.ComposeBgra(day, night, destination, 1, 1, 0, sunLongitude, CancellationToken.None);

        Assert.Equal(new byte[] { expected, expected, expected, 255 }, destination);
    }

    /// <summary>Stops composition when another projection supersedes it.</summary>
    [Fact]
    public void CompositionHonorsCancellation()
    {
        Assert.Throws<OperationCanceledException>(() => WorldMapLightingProjection.ComposeBgra(
            new byte[4], new byte[4], new byte[4], 1, 1, 0, 0, new CancellationToken(canceled: true)));
    }
}

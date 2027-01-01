// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Diagnostics.Monitoring.EventPipe;
using Microsoft.Diagnostics.Monitoring.TestCommon;
using Microsoft.Diagnostics.Monitoring.WebApi;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Diagnostics.Monitoring.Tool.UnitTests
{
    [TargetFrameworkMonikerTrait(TargetFrameworkMonikerExtensions.CurrentTargetFrameworkMoniker)]
    public sealed class MetricsFormattingTests
    {
        private ITestOutputHelper _outputHelper;

        private readonly string MeterName = "MeterName";
        private readonly string InstrumentName = "InstrumentName";
        private readonly DateTime Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(10000000).DateTime;
        private readonly ILogger<MetricsStoreService> _logger;

        private const int MetricCount = 1;
        private const int Value1 = 1;
        private const int Value2 = 2;
        private const int Value3 = 3;
        private const int IntervalSeconds = 10;

        public MetricsFormattingTests(ITestOutputHelper outputHelper)
        {
            _outputHelper = outputHelper;

            LoggerFactory factory = new LoggerFactory();
            _logger = factory.CreateLogger<MetricsStoreService>();
        }

        [Fact]
        public async Task HistogramFormat_Test()
        {
            List<ICounterPayload> payload = new();

            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            payload.Add(new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, string.Empty,
                new Quantile[] { new Quantile(0.5, Value1), new Quantile(0.95, Value2), new Quantile(0.99, Value3) },
                Timestamp));

            using MemoryStream stream = await GetMetrics(payload);
            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload[0].CounterMetadata.CounterName}";

            const string quantile_50 = "{quantile=\"0.5\"}";
            const string quantile_95 = "{quantile=\"0.95\"}";
            const string quantile_99 = "{quantile=\"0.99\"}";

            Assert.Equal(5, lines.Count);
            Assert.Equal(FormattableString.Invariant($"# HELP {metricName}{payload[0].Unit} {payload[0].DisplayName}"), lines[0]);
            Assert.Equal(FormattableString.Invariant($"# TYPE {metricName} summary"), lines[1]);
            Assert.Equal(FormattableString.Invariant($"{metricName}{quantile_50} {Value1}"), lines[2]);
            Assert.Equal(FormattableString.Invariant($"{metricName}{quantile_95} {Value2}"), lines[3]);
            Assert.Equal(FormattableString.Invariant($"{metricName}{quantile_99} {Value3}"), lines[4]);
        }

        [Fact]
        public async Task HistogramFormat_Test_Tags()
        {
            List<ICounterPayload> payload = new();

            string meterTags = "MeterTagKey=MeterTagValue,MeterTagKey2=MeterTagValue2";
            string instrumentTags = "InstrumentTagKey=InstrumentTagValue,InstrumentTagKey2=InstrumentTagValue2";

            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: meterTags, instrumentTags: instrumentTags, scopeHash: null);

            payload.Add(new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, string.Empty,
                new Quantile[] { new Quantile(0.5, Value1), new Quantile(0.95, Value2), new Quantile(0.99, Value3) },
                Timestamp));

            using MemoryStream stream = await GetMetrics(payload);
            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload[0].CounterMetadata.CounterName}";

            const string quantile_50 = "{MeterTagKey=\"MeterTagValue\", MeterTagKey2=\"MeterTagValue2\", InstrumentTagKey=\"InstrumentTagValue\", InstrumentTagKey2=\"InstrumentTagValue2\", quantile=\"0.5\"}";
            const string quantile_95 = "{MeterTagKey=\"MeterTagValue\", MeterTagKey2=\"MeterTagValue2\", InstrumentTagKey=\"InstrumentTagValue\", InstrumentTagKey2=\"InstrumentTagValue2\", quantile=\"0.95\"}";
            const string quantile_99 = "{MeterTagKey=\"MeterTagValue\", MeterTagKey2=\"MeterTagValue2\", InstrumentTagKey=\"InstrumentTagValue\", InstrumentTagKey2=\"InstrumentTagValue2\", quantile=\"0.99\"}";

            Assert.Equal(5, lines.Count);
            Assert.Equal(FormattableString.Invariant($"# HELP {metricName}{payload[0].Unit} {payload[0].DisplayName}"), lines[0]);
            Assert.Equal(FormattableString.Invariant($"# TYPE {metricName} summary"), lines[1]);
            Assert.Equal(FormattableString.Invariant($"{metricName}{quantile_50} {Value1}"), lines[2]);
            Assert.Equal(FormattableString.Invariant($"{metricName}{quantile_95} {Value2}"), lines[3]);
            Assert.Equal(FormattableString.Invariant($"{metricName}{quantile_99} {Value3}"), lines[4]);
        }

        [Fact]
        public async Task GaugeFormat_Test()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            ICounterPayload payload = new GaugePayload(counterInfo, "DisplayName", "", null, Value1, Timestamp);

            MemoryStream stream = await GetMetrics(new() { payload });

            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload.CounterMetadata.CounterName}";

            Assert.Equal(3, lines.Count);
            Assert.Equal(FormattableString.Invariant($"# HELP {metricName}{payload.Unit} {payload.DisplayName}"), lines[0]);
            Assert.Equal(FormattableString.Invariant($"# TYPE {metricName} gauge"), lines[1]);
            Assert.Equal(FormattableString.Invariant($"{metricName} {payload.Value} {new DateTimeOffset(payload.Timestamp).ToUnixTimeMilliseconds()}"), lines[2]);
        }

        [Fact]
        public async Task CounterFormat_Test()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            ICounterPayload payload = new RatePayload(counterInfo, "DisplayName", "", null, Value1, IntervalSeconds, Timestamp);

            MemoryStream stream = await GetMetrics(new() { payload });

            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload.CounterMetadata.CounterName}";

            Assert.Equal(3, lines.Count);
            Assert.Equal($"# HELP {metricName}{payload.Unit} {payload.DisplayName}", lines[0]);
            Assert.Equal($"# TYPE {metricName} gauge", lines[1]);
            Assert.Equal($"{metricName} {payload.Value} {new DateTimeOffset(payload.Timestamp).ToUnixTimeMilliseconds()}", lines[2]);
        }

        [Fact]
        public async Task CounterFormat_Test_Tags()
        {
            string meterTags = "MeterTagKey=MeterTagValue,MeterTagKey2=MeterTagValue2";
            string instrumentTags = "InstrumentTagKey=InstrumentTagValue,InstrumentTagKey2=InstrumentTagValue2";
            string scopeHash = "123";

            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags, instrumentTags, scopeHash);

            ICounterPayload payload = new RatePayload(counterInfo, "DisplayName", "", null, Value1, IntervalSeconds, Timestamp);

            MemoryStream stream = await GetMetrics(new() { payload });

            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload.CounterMetadata.CounterName}";
            string metricTags = "{MeterTagKey=\"MeterTagValue\", MeterTagKey2=\"MeterTagValue2\", InstrumentTagKey=\"InstrumentTagValue\", InstrumentTagKey2=\"InstrumentTagValue2\"}";

            Assert.Equal(3, lines.Count);
            Assert.Equal($"# HELP {metricName}{payload.Unit} {payload.DisplayName}", lines[0]);
            Assert.Equal($"# TYPE {metricName} gauge", lines[1]);
            Assert.Equal($"{metricName}{metricTags} {payload.Value} {new DateTimeOffset(payload.Timestamp).ToUnixTimeMilliseconds()}", lines[2]);
        }

        [Fact]
        public async Task UpDownCounterFormat_Test()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            ICounterPayload payload = new UpDownCounterPayload(counterInfo, "DisplayName", "", null, Value1, Timestamp);

            MemoryStream stream = await GetMetrics(new() { payload });

            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload.CounterMetadata.CounterName}";

            Assert.Equal(3, lines.Count);
            Assert.Equal(FormattableString.Invariant($"# HELP {metricName}{payload.Unit} {payload.DisplayName}"), lines[0]);
            Assert.Equal(FormattableString.Invariant($"# TYPE {metricName} gauge"), lines[1]);
            Assert.Equal(FormattableString.Invariant($"{metricName} {payload.Value} {new DateTimeOffset(payload.Timestamp).ToUnixTimeMilliseconds()}"), lines[2]);
        }

        [Fact]
        public async Task UpDownCounterFormat_Test_Tags()
        {
            string meterTags = "MeterTagKey=MeterTagValue,MeterTagKey2=MeterTagValue2";
            string instrumentTags = "InstrumentTagKey=InstrumentTagValue,InstrumentTagKey2=InstrumentTagValue2";
            string scopeHash = "123";

            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags, instrumentTags, scopeHash);

            ICounterPayload payload = new UpDownCounterPayload(counterInfo, "DisplayName", "", null, Value1, Timestamp);

            MemoryStream stream = await GetMetrics(new() { payload });

            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload.CounterMetadata.CounterName}";
            string metricTags = "{MeterTagKey=\"MeterTagValue\", MeterTagKey2=\"MeterTagValue2\", InstrumentTagKey=\"InstrumentTagValue\", InstrumentTagKey2=\"InstrumentTagValue2\"}";

            Assert.Equal(3, lines.Count);
            Assert.Equal(FormattableString.Invariant($"# HELP {metricName}{payload.Unit} {payload.DisplayName}"), lines[0]);
            Assert.Equal(FormattableString.Invariant($"# TYPE {metricName} gauge"), lines[1]);
            Assert.Equal(FormattableString.Invariant($"{metricName}{metricTags} {payload.Value} {new DateTimeOffset(payload.Timestamp).ToUnixTimeMilliseconds()}"), lines[2]);
        }

        [Fact]
        public async Task HistogramFormat_Test_MultipleTagSets()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            List<ICounterPayload> payload = new()
            {
                new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, "route=/a",
                    new Quantile[] { new Quantile(0.5, Value1) }, Timestamp),
                new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, "route=/b",
                    new Quantile[] { new Quantile(0.5, Value2) }, Timestamp),
            };

            using MemoryStream stream = await GetMetrics(payload);
            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{InstrumentName}";

            // One family header, then one series per tag set.
            Assert.Equal(4, lines.Count);
            Assert.Equal(FormattableString.Invariant($"# HELP {metricName}{payload[0].Unit} {payload[0].DisplayName}"), lines[0]);
            Assert.Equal(FormattableString.Invariant($"# TYPE {metricName} summary"), lines[1]);
            Assert.Contains(FormattableString.Invariant($"{metricName}{{route=\"/a\", quantile=\"0.5\"}} {Value1}"), lines);
            Assert.Contains(FormattableString.Invariant($"{metricName}{{route=\"/b\", quantile=\"0.5\"}} {Value2}"), lines);
        }

        [Fact]
        public async Task HistogramFormat_Test_MultipleTagSets_KeepsLatestPerTagSet()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            List<ICounterPayload> payload = new()
            {
                new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, "route=/a",
                    new Quantile[] { new Quantile(0.5, Value1) }, Timestamp),
                new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, "route=/b",
                    new Quantile[] { new Quantile(0.5, Value2) }, Timestamp),
                new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, "route=/a",
                    new Quantile[] { new Quantile(0.5, Value3) }, Timestamp),
            };

            using MemoryStream stream = await GetMetrics(payload);
            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{InstrumentName}";

            // A newer histogram for a tag set replaces the older one for the same tag set only.
            Assert.Equal(4, lines.Count);
            Assert.Equal(FormattableString.Invariant($"# TYPE {metricName} summary"), lines[1]);
            Assert.Contains(FormattableString.Invariant($"{metricName}{{route=\"/a\", quantile=\"0.5\"}} {Value3}"), lines);
            Assert.Contains(FormattableString.Invariant($"{metricName}{{route=\"/b\", quantile=\"0.5\"}} {Value2}"), lines);
        }

        [Fact]
        public async Task CounterFormat_Test_MultipleTagSets()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            ICounterPayload payload1 = new RatePayload(counterInfo, "DisplayName", "", "shard=0", Value1, IntervalSeconds, Timestamp);
            ICounterPayload payload2 = new RatePayload(counterInfo, "DisplayName", "", "shard=1", Value2, IntervalSeconds, Timestamp);

            // MetricCount is 1, so each tag set must keep its own entry.
            MemoryStream stream = await GetMetrics(new() { payload1, payload2 });

            List<string> lines = ReadStream(stream);

            string metricName = $"{MeterName.ToLowerInvariant()}_{payload1.CounterMetadata.CounterName}";
            long timestamp = new DateTimeOffset(Timestamp).ToUnixTimeMilliseconds();

            Assert.Equal(4, lines.Count);
            Assert.Equal($"# HELP {metricName}{payload1.Unit} {payload1.DisplayName}", lines[0]);
            Assert.Equal($"# TYPE {metricName} gauge", lines[1]);
            Assert.Contains($"{metricName}{{shard=\"0\"}} {payload1.Value} {timestamp}", lines);
            Assert.Contains($"{metricName}{{shard=\"1\"}} {payload2.Value} {timestamp}", lines);
        }

        [Fact]
        public async Task MetricFamilies_Test_TagSetsAreWrittenTogether()
        {
            CounterMetadata counterInfoA = new CounterMetadata(MeterName, "InstrumentA", meterTags: null, instrumentTags: null, scopeHash: null);
            CounterMetadata counterInfoB = new CounterMetadata(MeterName, "InstrumentB", meterTags: null, instrumentTags: null, scopeHash: null);

            // Interleave the instruments: the output must still have one HELP/TYPE per family,
            // with all series of a family directly after its TYPE line.
            List<ICounterPayload> payload = new()
            {
                new GaugePayload(counterInfoA, "DisplayName", "", "tag=x", Value1, Timestamp),
                new GaugePayload(counterInfoB, "DisplayName", "", null, Value2, Timestamp),
                new GaugePayload(counterInfoA, "DisplayName", "", "tag=y", Value3, Timestamp),
            };

            using MemoryStream stream = await GetMetrics(payload);
            List<string> lines = ReadStream(stream);

            string metricNameA = $"{MeterName.ToLowerInvariant()}_InstrumentA";
            string metricNameB = $"{MeterName.ToLowerInvariant()}_InstrumentB";
            long timestamp = new DateTimeOffset(Timestamp).ToUnixTimeMilliseconds();

            Assert.Equal(7, lines.Count);
            Assert.Equal(2, lines.FindAll(line => line.StartsWith("# HELP ", StringComparison.Ordinal)).Count);

            int typeA = lines.IndexOf($"# TYPE {metricNameA} gauge");
            Assert.True(typeA > 0);
            string[] expectedA =
            {
                $"{metricNameA}{{tag=\"x\"}} {Value1} {timestamp}",
                $"{metricNameA}{{tag=\"y\"}} {Value3} {timestamp}",
            };
            string[] actualA = { lines[typeA + 1], lines[typeA + 2] };
            Array.Sort(expectedA, StringComparer.Ordinal);
            Array.Sort(actualA, StringComparer.Ordinal);
            Assert.Equal(expectedA, actualA);

            int typeB = lines.IndexOf($"# TYPE {metricNameB} gauge");
            Assert.True(typeB > 0);
            Assert.Equal($"{metricNameB} {Value2} {timestamp}", lines[typeB + 1]);
        }

        [Fact]
        public async Task EndedTagSet_Test_IsRemoved()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            // room=b stops reporting after the first interval. The runtime then publishes an event without a value for it.
            List<ICounterPayload> payload = new()
            {
                new GaugePayload(counterInfo, "DisplayName", "", "room=a", Value1, GetTimestamp(interval: 0)),
                new GaugePayload(counterInfo, "DisplayName", "", "room=b", Value2, GetTimestamp(interval: 0)),
                new GaugePayload(counterInfo, "DisplayName", "", "room=a", Value1, GetTimestamp(interval: 1)),
                new CounterEndedPayload(counterInfo, GetTimestamp(interval: 1)),
            };

            string metricName = $"{MeterName.ToLowerInvariant()}_{InstrumentName}";
            string endedSeries = $"{metricName}{{room=\"b\"}} {Value2} {new DateTimeOffset(GetTimestamp(interval: 0)).ToUnixTimeMilliseconds()}";

            // The last value stays for MetricCount intervals, so that it can still be scraped.
            using MemoryStream stream = await GetMetrics(payload);
            Assert.Contains(endedSeries, ReadStream(stream));

            payload.Add(new GaugePayload(counterInfo, "DisplayName", "", "room=a", Value1, GetTimestamp(interval: 2)));
            payload.Add(new CounterEndedPayload(counterInfo, GetTimestamp(interval: 2)));

            using MemoryStream laterStream = await GetMetrics(payload);
            List<string> lines = ReadStream(laterStream);

            Assert.Equal(3, lines.Count);
            Assert.Equal($"{metricName}{{room=\"a\"}} {Value1} {new DateTimeOffset(GetTimestamp(interval: 2)).ToUnixTimeMilliseconds()}", lines[2]);
        }

        [Fact]
        public async Task EndedInstrument_Test_IsRemoved()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            using MemoryStream stream = await GetMetrics(new()
            {
                new GaugePayload(counterInfo, "DisplayName", "", null, Value1, GetTimestamp(interval: 0)),
                new CounterEndedPayload(counterInfo, GetTimestamp(interval: 1)),
                new CounterEndedPayload(counterInfo, GetTimestamp(interval: 2)),
            });

            Assert.Empty(ReadStream(stream));
        }

        [Fact]
        public async Task IdleHistogramTagSet_Test_IsRemoved()
        {
            CounterMetadata counterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            AggregatePercentilePayload CreatePayload(string tags, int interval, params Quantile[] quantiles) =>
                new AggregatePercentilePayload(counterInfo, "DisplayName", string.Empty, tags, quantiles, GetTimestamp(interval));

            // A histogram tag set without new measurements is published without quantiles.
            using MemoryStream stream = await GetMetrics(new()
            {
                CreatePayload("route=/a", interval: 0, new Quantile(0.5, Value1)),
                CreatePayload("route=/b", interval: 0, new Quantile(0.5, Value2)),
                CreatePayload("route=/a", interval: 1, new Quantile(0.5, Value1)),
                CreatePayload("route=/b", interval: 1),
                CreatePayload("route=/a", interval: 2, new Quantile(0.5, Value3)),
                CreatePayload("route=/b", interval: 2),
            });
            List<string> lines = ReadStream(stream);

            Assert.Equal(3, lines.Count);
            Assert.Equal($"{MeterName.ToLowerInvariant()}_{InstrumentName}{{route=\"/a\", quantile=\"0.5\"}} {Value3}", lines[2]);
        }

        [Fact]
        public async Task ProviderIntervals_Test_DoNotRemoveActiveSeries()
        {
            const string EventCounterProvider = "Provider";
            CounterMetadata meterInfo = new CounterMetadata(MeterName, InstrumentName, meterTags: null, instrumentTags: null, scopeHash: null);

            GlobalCounterOptions counterOptions = new()
            {
                IntervalSeconds = IntervalSeconds,
                Providers = new Dictionary<string, GlobalProviderOptions>()
                {
                    // Longer than the global interval: applies to the event counters of the provider.
                    { EventCounterProvider, new GlobalProviderOptions() { IntervalSeconds = 6 * IntervalSeconds } },
                    // Shorter than the global interval: does not apply to meters.
                    { MeterName, new GlobalProviderOptions() { IntervalSeconds = 1 } },
                }
            };

            // Each provider is at the start of a new interval: one series has its new value, the other does not have it yet.
            // The meter is far ahead of the event counters, which must not affect them.
            using MemoryStream stream = await GetMetrics(new()
            {
                CreateEventCounterPayload(EventCounterProvider, "counter1", GetTimestamp(interval: 0)),
                CreateEventCounterPayload(EventCounterProvider, "counter2", GetTimestamp(interval: 0)),
                CreateEventCounterPayload(EventCounterProvider, "counter1", GetTimestamp(interval: 6)),
                new GaugePayload(meterInfo, "DisplayName", "", "room=a", Value1, GetTimestamp(interval: 100)),
                new GaugePayload(meterInfo, "DisplayName", "", "room=b", Value1, GetTimestamp(interval: 100)),
                new GaugePayload(meterInfo, "DisplayName", "", "room=a", Value1, GetTimestamp(interval: 101)),
            }, counterOptions);

            List<string> series = ReadStream(stream).FindAll(line => !line.StartsWith('#'));

            Assert.Equal(4, series.Count);
        }

        private DateTime GetTimestamp(int interval) => Timestamp.AddSeconds(interval * IntervalSeconds);

        private static EventCounterPayload CreateEventCounterPayload(string providerName, string counterName, DateTime timestamp) =>
            new EventCounterPayload(timestamp, providerName, counterName, "DisplayName", string.Empty, Value1, CounterType.Metric, IntervalSeconds, IntervalSeconds, string.Empty);

        private async Task<MemoryStream> GetMetrics(List<ICounterPayload> payloads, GlobalCounterOptions counterOptions = null)
        {
            counterOptions ??= new GlobalCounterOptions() { IntervalSeconds = IntervalSeconds };

            IMetricsStore metricsStore = new MetricsStore(_logger, MetricCount, () => counterOptions);

            foreach (var payload in payloads)
            {
                metricsStore.AddMetric(payload);
            }

            var outputStream = new MemoryStream();
            await metricsStore.SnapshotMetrics(outputStream, CancellationToken.None);

            return outputStream;
        }

        private static List<string> ReadStream(Stream stream)
        {
            var lines = new List<string>();

            stream.Position = 0;
            using (var reader = new StreamReader(stream))
            {
                while (!reader.EndOfStream)
                {
                    lines.Add(reader.ReadLine());
                }
            }

            return lines;
        }
    }
}

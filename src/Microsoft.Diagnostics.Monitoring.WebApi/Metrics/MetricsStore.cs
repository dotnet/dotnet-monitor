// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Diagnostics.Monitoring.EventPipe;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Diagnostics.Monitoring.WebApi
{
    /// <summary>
    /// Stores metrics, and produces a snapshot in Prometheus exposition format.
    /// </summary>
    internal sealed class MetricsStore : IMetricsStore
    {
        private sealed class MetricKey
        {
            private readonly string _providerName;
            private readonly string _counterName;
            private readonly string _tags;

            public MetricKey(ICounterPayload metric)
            {
                _providerName = metric.CounterMetadata.ProviderName;
                _counterName = metric.CounterMetadata.CounterName;

                // Each tag set is a separate Prometheus series, so it gets its own entry.
                _tags = metric.CombineTags();
            }

            public override int GetHashCode()
            {
                HashCode code = new HashCode();
                code.Add(_providerName);
                code.Add(_counterName);
                code.Add(_tags);
                return code.ToHashCode();
            }

            public override bool Equals(object? obj)
            {
                if (obj is MetricKey metricKey)
                {
                    return string.Equals(_providerName, metricKey._providerName, StringComparison.Ordinal) &&
                        string.Equals(_counterName, metricKey._counterName, StringComparison.Ordinal) &&
                        string.Equals(_tags, metricKey._tags, StringComparison.Ordinal);
                }
                return false;
            }
        }

        private Dictionary<MetricKey, Queue<ICounterPayload>> _allMetrics = new Dictionary<MetricKey, Queue<ICounterPayload>>();
        private readonly int _maxMetricCount;
        private readonly Func<GlobalCounterOptions> _getCounterOptions;
        private ILogger<MetricsStoreService> _logger;

        // The time of the last payload of each provider, including payloads without a value. Series are aged against this
        // and not against the current time, because payload timestamps come from the clock of the target process.
        private readonly Dictionary<string, DateTime> _lastPayloadTimes = new(StringComparer.Ordinal);

        private HashSet<string> _observedErrorMessages = new();
        private HashSet<(string provider, string counter)> _observedEndedCounters = new();

        public MetricsStore(ILogger<MetricsStoreService> logger, int maxMetricCount, Func<GlobalCounterOptions> getCounterOptions)
        {
            if (maxMetricCount < 1)
            {
                throw new ArgumentException(Strings.ErrorMessage_InvalidMetricCount);
            }
            _maxMetricCount = maxMetricCount;
            _getCounterOptions = getCounterOptions;
            _logger = logger;
        }

        public void AddMetric(ICounterPayload metric)
        {
            if (metric is AggregatePercentilePayload payload && !payload.Quantiles.Any())
            {
                // If histogram data is not generated in the monitored app, we can get Histogram events that do not contain quantiles.
                // They have no value to store, but they show that the provider is still publishing.
                UpdateLastPayloadTime(metric);
                return;
            }
            //Do not accept CounterEnded payloads.
            if (metric is CounterEndedPayload counterEnded)
            {
                if (_observedEndedCounters.Add((counterEnded.CounterMetadata.ProviderName, counterEnded.CounterMetadata.CounterName)))
                {
                    _logger.CounterEndedPayload(counterEnded.CounterMetadata.CounterName);
                }
                // The payload does not say which tag set ended, so the series cannot be removed here. SnapshotMetrics
                // removes it once it has missed enough intervals.
                UpdateLastPayloadTime(metric);
                return;
            }
            if (metric is ErrorPayload errorPayload)
            {
                if (_observedErrorMessages.Add(errorPayload.ErrorMessage))
                {
                    // We only show unique errors once. For example, if a rate callback throws an exception,
                    // we will receive an error message every 5 seconds. However, we only log the message the first time.
                    // Error payload information is not tied to a particular provider or counter name.
                    _logger.ErrorPayload(errorPayload.ErrorMessage);
                }
                return;
            }
            if (!metric.EventType.IsValuePublishedEvent())
            {
                // Do we want to do anything with this payload?
                return;
            }

            lock (_allMetrics)
            {
                UpdateLastPayloadTime(metric);

                var metricKey = new MetricKey(metric);
                if (!_allMetrics.TryGetValue(metricKey, out Queue<ICounterPayload>? metrics))
                {
                    metrics = new Queue<ICounterPayload>();
                    _allMetrics.Add(metricKey, metrics);
                }
                metrics.Enqueue(metric);
                if (metrics.Count > _maxMetricCount)
                {
                    metrics.Dequeue();
                }

                // CONSIDER We only keep 1 histogram representation per snapshot. Is it meaningful for Prometheus to see previous histograms? These are not timestamped.
                if ((metrics.Count > 1) && (metric is AggregatePercentilePayload))
                {
                    metrics.Dequeue();
                }
            }
        }

        public async Task SnapshotMetrics(Stream outputStream, CancellationToken token)
        {
            Dictionary<MetricKey, Queue<ICounterPayload>>? copy = null;
            lock (_allMetrics)
            {
                RemoveEndedSeries();

                copy = new Dictionary<MetricKey, Queue<ICounterPayload>>();
                foreach (var metricGroup in _allMetrics)
                {
                    copy.Add(metricGroup.Key, new Queue<ICounterPayload>(metricGroup.Value));
                }
            }

            await using var writer = new StreamWriter(outputStream, EncodingCache.UTF8NoBOMNoThrow, bufferSize: 1024, leaveOpen: true);
            writer.NewLine = "\n";

            // The tag sets of an instrument are series of one metric family: write the family's
            // HELP and TYPE once, followed by all of its series.
            foreach (IGrouping<string, Queue<ICounterPayload>> metricFamily in copy.Values.GroupBy(GetMetricName, StringComparer.Ordinal))
            {
                string metricName = metricFamily.Key;
                ICounterPayload metricInfo = metricFamily.First().First();

                await WriteMetricHeader(metricInfo, writer, metricName);

                foreach (Queue<ICounterPayload> metricGroup in metricFamily)
                {
                    foreach (ICounterPayload metric in metricGroup)
                    {
                        if (metric is AggregatePercentilePayload aggregatePayload)
                        {
                            // Summary quantiles must appear from smallest to largest
                            foreach (Quantile quantile in aggregatePayload.Quantiles.OrderBy(q => q.Percentage))
                            {
                                string metricValue = PrometheusDataModel.GetPrometheusNormalizedValue(metric.Unit, quantile.Value);
                                string metricLabels = GetMetricLabels(metric, quantile.Percentage);
                                await WriteMetricDetails(writer, metric, metricName, metricValue, metricLabels);
                            }
                        }
                        else
                        {
                            string metricValue = PrometheusDataModel.GetPrometheusNormalizedValue(metric.Unit, metric.Value);
                            string metricLabels = GetMetricLabels(metric, quantile: null);
                            await WriteMetricDetails(writer, metric, metricName, metricValue, metricLabels);
                        }
                    }
                }
            }
        }

        private void UpdateLastPayloadTime(ICounterPayload metric)
        {
            lock (_allMetrics)
            {
                _lastPayloadTimes[metric.CounterMetadata.ProviderName] = metric.Timestamp.ToUniversalTime();
            }
        }

        /// <summary>
        /// Removes the series that no longer receive values while their provider is still publishing.
        /// Must be called with the lock held.
        /// </summary>
        private void RemoveEndedSeries()
        {
            GlobalCounterOptions counterOptions = _getCounterOptions();

            foreach ((MetricKey key, Queue<ICounterPayload> metrics) in _allMetrics)
            {
                ICounterPayload newest = metrics.Last();
                string providerName = newest.CounterMetadata.ProviderName;

                // All meters are published at the global interval. Only event counters can have their own.
                float intervalSeconds = newest.IsMeter ?
                    counterOptions.GetIntervalSeconds() :
                    counterOptions.GetProviderSpecificInterval(providerName);

                // Keep the last value for as many intervals as we keep data points, so that a scraper that uses the
                // recommended interval (MetricCount * IntervalSeconds) still gets it. The extra half interval absorbs jitter.
                double maxAgeSeconds = (_maxMetricCount + 0.5) * intervalSeconds;

                if ((_lastPayloadTimes[providerName] - newest.Timestamp.ToUniversalTime()).TotalSeconds > maxAgeSeconds)
                {
                    _allMetrics.Remove(key);
                }
            }
        }

        private static string GetMetricName(Queue<ICounterPayload> metrics)
        {
            ICounterPayload metricInfo = metrics.Peek();
            return PrometheusDataModel.GetPrometheusNormalizedName(metricInfo.CounterMetadata.ProviderName, metricInfo.CounterMetadata.CounterName, metricInfo.Unit);
        }

        private static string GetMetricLabels(ICounterPayload metric, double? quantile)
        {
            string allMetadata = metric.CombineTags();

            char separator = IsMeter(metric) ? '=' : ':';
            var metadataValues = CounterUtilities.GetMetadata(allMetadata, separator);
            if (quantile.HasValue)
            {
                metadataValues.Add("quantile", quantile.Value.ToString(CultureInfo.InvariantCulture));
            }

            var keyValuePairs = from pair in metadataValues
                                select PrometheusDataModel.GetPrometheusNormalizedLabel(pair.Key, pair.Value);

            string metricLabels = string.Join(", ", keyValuePairs);

            return metricLabels;
        }

        //HACK We should make this easier in the base api
        private static bool IsMeter(ICounterPayload payload) =>
            payload switch
            {
                GaugePayload or PercentilePayload or CounterEndedPayload or RatePayload or AggregatePercentilePayload or UpDownCounterPayload => true,
                _ => false
            };

        private static async Task WriteMetricHeader(ICounterPayload metricInfo, StreamWriter writer, string metricName)
        {
            if ((!metricInfo.EventType.IsError()) && (metricInfo.EventType != EventType.CounterEnded))
            {
                string metricType = GetMetricType(metricInfo.EventType);

                await writer.WriteLineAsync(FormattableString.Invariant($"# HELP {metricName} {metricInfo.DisplayName}"));
                await writer.WriteLineAsync(FormattableString.Invariant($"# TYPE {metricName} {metricType}"));
            }
        }

        private static string GetMetricType(EventType eventType)
        {
            switch (eventType)
            {
                // In Prometheus, rates are treated as gauges due to their non-monotonic nature
                case EventType.Rate:
                case EventType.UpDownCounter:
                case EventType.Gauge:
                    return "gauge";
                case EventType.Histogram:
                    return "summary";
                case EventType.HistogramLimitError:
                case EventType.TimeSeriesLimitError:
                case EventType.ErrorTargetProcess:
                case EventType.MultipleSessionsNotSupportedError:
                case EventType.MultipleSessionsConfiguredIncorrectlyError:
                case EventType.ObservableInstrumentCallbackError:
                default:
                    return string.Empty; // Not sure this is how we want to do it.
            }
        }

        private static async Task WriteMetricDetails(
                    StreamWriter writer,
                    ICounterPayload metric,
                    string metricName,
                    string metricValue,
                    string metricLabels)
        {
            await writer.WriteAsync(metricName);
            if (!string.IsNullOrWhiteSpace(metricLabels))
            {
                await writer.WriteAsync("{" + metricLabels + "}");
            }

            string lineSuffix = metric is AggregatePercentilePayload ? string.Empty : FormattableString.Invariant($" {new DateTimeOffset(metric.Timestamp).ToUnixTimeMilliseconds()}");

            await writer.WriteLineAsync(FormattableString.Invariant($" {metricValue}{lineSuffix}"));
        }

        public void Clear()
        {
            lock (_allMetrics)
            {
                _allMetrics.Clear();
                _lastPayloadTimes.Clear();
            }
        }

        public void Dispose()
        {
        }
    }
}

"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import dashboardStyles from "../dashboard.module.css";
import styles from "./analytics.module.css";

type AnalyticsRange = "1h" | "24h" | "7d" | "30d";

type TrafficPoint = {
    timestampUtc: string;
    requests: number;
    requestsPerSecond: number;
};

type BackendPoint = {
    timestampUtc: string;
    totalRequests: number;
    successfulRequests: number;
    failedRequests: number;
    averageResponseTimeMs: number;
    metricsAvailable: boolean;
};

type BackendSummary = {
    backendId: string;
    totalRequests: number;
    successfulRequests: number;
    failedRequests: number;
    averageResponseTimeMs: number;
    dataPoints: BackendPoint[];
};

type HealthEvent = {
    id: number;
    backendId: string;
    status: string;
    message: string;
    occurredAtUtc: string;
};

type AnalyticsData = {
    range: AnalyticsRange;
    fromUtc: string;
    toUtc: string;
    traffic: {
        totalRequests: number;
        averageRequestsPerSecond: number;
        dataPoints: TrafficPoint[];
    };
    backends: BackendSummary[];
    healthEvents: {
        totalEvents: number;
        unhealthyEvents: number;
        recoveryEvents: number;
        data: HealthEvent[];
    };
};

type BackendTrafficPoint = {
    timestampUtc: string;
    requests: Record<string, number>;
    downBackends: string[];
};

type LoadState = "loading" | "connected" | "error";

const backendColors = [
    "var(--primary)",            // #635bdb
    "var(--success)",            // #16a36a
    "var(--warning)",            // #d99427
    "var(--foreground-muted)",   // #929caf
    "#a29cf0",                   // lighter primary, fifth backend
];

const navigation = [
    { label: "Overview", href: "/", active: false },
    { label: "Infrastructure", href: "/infrastructure", active: false },
    { label: "Experiment Center", href: "/experimentCenter", active: false },
    { label: "Analytics", href: "/analytics", active: true },
];

const ranges: { value: AnalyticsRange; label: string }[] = [
    { value: "1h", label: "Last hour" },
    { value: "24h", label: "24 hours" },
    { value: "7d", label: "7 days" },
    { value: "30d", label: "30 days" },
];

const healthFilters = [
    { label: "All", value: "all" },
    { label: "Healthy", value: "healthy" },
    { label: "Unhealthy", value: "unhealthy" },
    { label: "Recovered", value: "recovered" },
];

const numberFormatter = new Intl.NumberFormat();

function formatNumber(value: number | undefined) {
    return numberFormatter.format(value ?? 0);
}

function formatLatency(value: number | undefined) {
    if (value === undefined || !Number.isFinite(value)) return "—";
    return `${value.toFixed(2)} ms`;
}

function formatDateTime(value: string) {
    const date = new Date(value);

    if (!Number.isFinite(date.getTime())) return "Time unavailable";

    return date.toLocaleString(undefined, {
        month: "short",
        day: "numeric",
        hour: "2-digit",
        minute: "2-digit",
    });
}

function formatShortTime(value: string, range: AnalyticsRange) {
    const date = new Date(value);

    if (!Number.isFinite(date.getTime())) return "";

    if (range === "1h" || range === "24h") {
        return date.toLocaleTimeString([], {
            hour: "2-digit",
            minute: "2-digit",
        });
    }

    return date.toLocaleDateString([], {
        month: "short",
        day: "numeric",
    });
}

function getEventTone(status: string) {
    const normalized = status.toLowerCase();

    if (normalized.includes("unhealthy")) return styles.eventUnhealthy;
    if (normalized.includes("recover")) return styles.eventRecovered;
    if (normalized.includes("healthy")) return styles.eventHealthy;

    return styles.eventUnknown;
}

function getEventLabel(status: string) {
    switch (status.toLowerCase()) {
        case "healthy":
            return "Healthy";
        case "unhealthy":
            return "Unhealthy";
        case "recovered":
            return "Recovered";
        default:
            return status;
    }
}

export default function AnalyticsPage() {
    const [range, setRange] = useState<AnalyticsRange>("24h");
    const [data, setData] = useState<AnalyticsData | null>(null);
    const [loadState, setLoadState] = useState<LoadState>("loading");
    const [errorMessage, setErrorMessage] = useState("");
    const [lastUpdated, setLastUpdated] = useState<string | null>(null);
    const [showAll, setShowAll] = useState(false);
    const [healthFilter, setHealthFilter] = useState("all");


    const loadAnalytics = useCallback(async () => {
        try {
            setLoadState((current) =>
                current === "connected" ? "connected" : "loading",
            );

            const params = new URLSearchParams({
                range,
                health: healthFilter,
            });

            const response = await fetch(
                `/api/analytics/overview?${params.toString()}`,
                {
                    method: "GET",
                    cache: "no-store",
                    headers: {
                        Accept: "application/json",
                    },
                },
            );

            if (!response.ok) {
                throw new Error(
                    `Analytics API returned HTTP ${response.status}`,
                );
            }

            const result = (await response.json()) as AnalyticsData;

            setData(result);
            setLoadState("connected");
            setErrorMessage("");
            setLastUpdated(new Date().toISOString());
        } catch (error) {
            setLoadState("error");
            setErrorMessage(
                error instanceof Error
                    ? error.message
                    : "Unable to load historical analytics.",
            );
        }
    }, [range, healthFilter]);



    useEffect(() => {
        void loadAnalytics();

        const interval = window.setInterval(() => {
            void loadAnalytics();
        }, 30000);

        return () => window.clearInterval(interval);
    }, [loadAnalytics]);

    const trafficPoints = data?.traffic.dataPoints ?? [];
    const backends = data?.backends ?? [];
    const events = data?.healthEvents.data ?? [];

    const filteredEvents = useMemo(() => {
        if (healthFilter === "all") return events;
        return events.filter(
            (event) => event.status.toLowerCase() === healthFilter,
        );
    }, [events, healthFilter]);

    const visibleEvents = showAll
        ? filteredEvents
        : filteredEvents.slice(0, 4);

    const maxTraffic = Math.max(
        1,
        ...trafficPoints.map((point) => point.requests),
    );

    const maxBackendRequests = Math.max(
        1,
        ...backends.map((backend) => backend.totalRequests),
    );

    const totalSuccessful = backends.reduce(
        (total, backend) => total + backend.successfulRequests,
        0,
    );

    const totalFailed = backends.reduce(
        (total, backend) => total + backend.failedRequests,
        0,
    );

    const totalBackendRequests = backends.reduce(
        (total, backend) => total + backend.totalRequests,
        0,
    );

    const successRate =
        totalBackendRequests > 0
            ? (totalSuccessful / totalBackendRequests) * 100
            : null;

    const averageLatency = useMemo(() => {
        const available = backends.filter(
            (backend) => Number.isFinite(backend.averageResponseTimeMs),
        );

        if (available.length === 0) return null;

        return (
            available.reduce(
                (total, backend) => total + backend.averageResponseTimeMs,
                0,
            ) / available.length
        );
    }, [backends]);

    const trafficMaxLabel = formatNumber(maxTraffic);

    return (
        <div>
            <main className={dashboardStyles.main}>
                <header className="header">

                    <div className="brand">

                        <div className="brandText">
                            <span className="brandName">balancely</span>
                            <span className="brandCaption">LOAD BALANCER</span>
                        </div>

                    </div>

                    <nav className="navigation" aria-label="Main navigation">
                        {navigation.map((item) =>
                        (
                            <a key={item.label} href={item.href} className={`navItem ${item.active ? "navItemActive" : ""
                                }`} aria-current={item.active ? "page" : undefined} title={item.label}>
                                <span>{item.label}</span>
                            </a>
                        )
                        )}
                    </nav>

                </header>

                <div className={dashboardStyles.content}>

                    {loadState === "error" && (
                        <div className={dashboardStyles.errorBanner} role="alert">
                            <div>
                                <strong>Analytics connection failed</strong>
                                <span>{errorMessage}</span>
                            </div>

                            <button
                                type="button"
                                onClick={() => void loadAnalytics()}
                                className={dashboardStyles.retryButton}
                            >
                                Retry
                            </button>
                        </div>
                    )}

                    <section className={styles.metricsGrid}>
                        <article className={dashboardStyles.metricCard}>
                            <div className={dashboardStyles.metricTop}>
                                <span>Total requests</span>
                            </div>
                            <div className={dashboardStyles.metricValue}>
                                {data ? formatNumber(data.traffic.totalRequests) : "—"}
                            </div>
                        </article>

                        <article className={dashboardStyles.metricCard}>
                            <div className={dashboardStyles.metricTop}>
                                <span>Average request rate</span>
                            </div>
                            <div className={dashboardStyles.metricValue}>
                                {data
                                    ? data.traffic.averageRequestsPerSecond.toFixed(2)
                                    : "—"}
                                <span className={dashboardStyles.metricUnit}>/ sec</span>
                            </div>
                        </article>

                        <article className={dashboardStyles.metricCard}>
                            <div className={dashboardStyles.metricTop}>
                                <span>Average backend latency</span>
                            </div>
                            <div className={dashboardStyles.metricValue}>
                                {averageLatency === null
                                    ? "—"
                                    : averageLatency.toFixed(2)}
                                <span className={dashboardStyles.metricUnit}>ms</span>
                            </div>
                        </article>

                        <article className={dashboardStyles.metricCard}>
                            <div className={dashboardStyles.metricTop}>
                                <span>Request success rate</span>
                            </div>
                            <div className={dashboardStyles.metricValue}>
                                {successRate === null
                                    ? "—"
                                    : `${successRate.toFixed(2)}%`}
                            </div>
                        </article>
                    </section>

                    <section className={styles.toolbar}>
                        <div className={styles.toolbarGroup}>
                            <div>
                                <span className={styles.toolbarLabel}>TIME RANGE</span>
                                <div className={styles.filterGroup}>
                                    {ranges.map((item) => (
                                        <button
                                            key={item.value}
                                            type="button"
                                            className={range === item.value ? styles.active : ""}
                                            onClick={() => setRange(item.value)}
                                            aria-pressed={range === item.value}
                                        >
                                            {item.label}
                                        </button>
                                    ))}
                                </div>
                            </div>

                            <span className={styles.updatedAt}>
                                {lastUpdated
                                    ? `Updated ${formatDateTime(lastUpdated)}`
                                    : "Waiting for analytics data"}
                            </span>
                        </div>

                        <div className={styles.toolbarGroup}>
                            <div>
                                <span className={styles.toolbarLabel}>EVENT HEALTH</span>
                                <div className={styles.filterGroup}>
                                    {healthFilters.map((item) => (
                                        <button
                                            key={item.value}
                                            type="button"
                                            className={healthFilter === item.value ? styles.active : ""}
                                            onClick={() => {
                                                setHealthFilter(item.value);
                                                setShowAll(false);
                                            }}
                                            aria-pressed={healthFilter === item.value}
                                        >
                                            {item.label}
                                        </button>
                                    ))}
                                </div>
                            </div>
                        </div>
                    </section>


                    <section className={styles.chartGrid}>
                        <article className={dashboardStyles.panel}>
                            <div className={dashboardStyles.panelHeader}>
                                <div>
                                    <h2>Traffic history</h2>
                                    <p>Requests recorded in each time bucket</p>
                                </div>
                                <span className={dashboardStyles.periodSelector}>
                                    {range}
                                </span>
                            </div>

                            <div className={styles.chartSummary}>
                                <strong>
                                    {data ? formatNumber(data.traffic.totalRequests) : "—"}
                                </strong>
                                <span>total requests in selected period</span>
                            </div>

                            <div className={styles.trafficChart}>
                                <div className={styles.axisLabels}>
                                    <span>{trafficMaxLabel}</span>
                                    <span>{formatNumber(maxTraffic * 0.75)}</span>
                                    <span>{formatNumber(maxTraffic * 0.5)}</span>
                                    <span>{formatNumber(maxTraffic * 0.25)}</span>
                                    <span>0</span>
                                </div>

                                <div className={styles.trafficPlot}>
                                    {[0, 25, 50, 75, 100].map((position) => (
                                        <div
                                            key={position}
                                            className={styles.gridLine}
                                            style={{ bottom: `${position}%` }}
                                        />
                                    ))}

                                    {trafficPoints.map((point, index) => {
                                        const height =
                                            point.requests > 0
                                                ? Math.max(
                                                    2,
                                                    (point.requests / maxTraffic) * 100,
                                                )
                                                : 0;

                                        return (
                                            <div
                                                className={styles.trafficColumn}
                                                key={`${point.timestampUtc}-${index}`}
                                                title={`${formatNumber(point.requests)} requests · ${formatDateTime(point.timestampUtc)}`}
                                            >
                                                <div
                                                    className={styles.trafficBar}
                                                    style={{ height: `${height}%` }}
                                                />
                                            </div>
                                        );
                                    })}

                                    {trafficPoints.length === 0 && (
                                        <p className={styles.emptyChart}>
                                            No traffic samples are available for this period.
                                        </p>
                                    )}
                                </div>
                            </div>

                            <div className={styles.chartAxis}>
                                <span>
                                    {trafficPoints.length > 0
                                        ? formatShortTime(trafficPoints[0].timestampUtc, range)
                                        : "—"}
                                </span>
                                <span>
                                    {trafficPoints.length > 0
                                        ? formatShortTime(
                                            trafficPoints[
                                                Math.floor(trafficPoints.length / 2)
                                            ].timestampUtc,
                                            range,
                                        )
                                        : "—"}
                                </span>
                                <span>
                                    {trafficPoints.length > 0
                                        ? formatShortTime(
                                            trafficPoints[trafficPoints.length - 1].timestampUtc,
                                            range,
                                        )
                                        : "—"}
                                </span>
                            </div>
                        </article>

                        <article className={dashboardStyles.panel}>
                            <div className={dashboardStyles.panelHeader}>
                                <div>
                                    <h2>Infrastructure health</h2>
                                    <p>Health transitions in the selected period</p>
                                </div>
                            </div>

                            <div className={styles.healthSummary}>
                                <div>
                                    <span className={styles.healthNumber}>
                                        {data ? data.healthEvents.totalEvents : "—"}
                                    </span>
                                    <span className={styles.healthLabel}>Total events</span>
                                </div>
                                <div className={styles.healthDivider} />
                                <div>
                                    <span className={styles.healthNumber}>
                                        {data ? data.healthEvents.unhealthyEvents : "—"}
                                    </span>
                                    <span className={styles.healthLabel}>Unhealthy</span>
                                </div>
                                <div className={styles.healthDivider} />
                                <div>
                                    <span className={styles.healthNumber}>
                                        {data ? data.healthEvents.recoveryEvents : "—"}
                                    </span>
                                    <span className={styles.healthLabel}>Recovered</span>
                                </div>
                            </div>

                            <div className={styles.healthEventList}>
                                {visibleEvents.map((event) => (
                                    <div className={styles.healthEvent} key={event.id}>
                                        <div className={styles.eventsStatusContainer}>
                                            <span className={`${styles.eventDot} ${getEventTone(event.status)}`}></span>
                                            <span className={styles.eventStatus}>{getEventLabel(event.status)}</span>
                                        </div>
                                        <div className={styles.healthEventBody}>
                                            <div className={styles.healthEventTop}>
                                                <strong>{event.backendId}</strong>
                                            </div>
                                            <span className={styles.eventMessage}>
                                                {event.message}
                                            </span>
                                        </div>
                                        <span className={styles.eventTime}>
                                            {formatDateTime(event.occurredAtUtc)}
                                        </span>
                                    </div>
                                ))}

                                {filteredEvents.length > 4 && (
                                    <button
                                        type="button"
                                        className={styles.healthEventbtn}
                                        onClick={() => setShowAll((prev) => !prev)}
                                    >
                                        {showAll ? "Show less" : `Show all (${filteredEvents.length})`}
                                    </button>
                                )}

                                {filteredEvents.length === 0 && (
                                    <p className={styles.emptyState}>
                                        {events.length === 0
                                            ? "No health events were recorded during this period."
                                            : `No ${healthFilter} events recorded during this period.`}
                                    </p>
                                )}
                            </div>
                        </article>
                    </section>

                    <section className={styles.backendSection}>
                        <article className={dashboardStyles.panel}>
                            <div className={dashboardStyles.panelHeader}>
                                <div>
                                    <h2>Traffic by backend</h2>
                                    <p>Requests handled by each backend in the selected period</p>
                                </div>
                                <span className={dashboardStyles.periodSelector}>
                                    {range}{healthFilter !== "all" ? ` · ${healthFilter}` : ""}
                                </span>
                            </div>

                            {backends.length === 0 ? (
                                <p className={styles.emptyState}>
                                    No backend metrics are available for this period.
                                </p>
                            ) : (
                                <div style={{ display: "flex", gap: 24, height: 260, padding: "16px 8px 0" }}>
                                    {backends.map((backend, index) => {
                                        const heightPct =
                                            backend.totalRequests > 0
                                                ? Math.max(2, (backend.totalRequests / maxBackendRequests) * 100)
                                                : 0;
                                        const share =
                                            totalBackendRequests > 0
                                                ? (backend.totalRequests / totalBackendRequests) * 100
                                                : 0;

                                        return (
                                            <div
                                                key={backend.backendId}
                                                style={{ flex: 1, display: "flex", flexDirection: "column", minWidth: 0 }}
                                                title={`${backend.backendId}: ${formatNumber(backend.totalRequests)} requests (${share.toFixed(1)}%)`}
                                            >
                                                <div style={{
                                                    flex: 1,
                                                    display: "flex",
                                                    flexDirection: "column",
                                                    justifyContent: "flex-end",
                                                    alignItems: "center",
                                                }}>
                                                    <span style={{ fontSize: 13, marginBottom: 6 }}>
                                                        {formatNumber(backend.totalRequests)}
                                                        <span style={{ color: "var(--foreground-secondary)" }}> · {share.toFixed(0)}%</span>
                                                    </span>
                                                    <div style={{
                                                        width: "60%",
                                                        maxWidth: 90,
                                                        height: `${heightPct}%`,
                                                        background: backendColors[index % backendColors.length],
                                                        borderRadius: "6px 6px 0 0",
                                                    }} />
                                                </div>
                                                <div style={{
                                                    textAlign: "center",
                                                    paddingTop: 8,
                                                    fontSize: 13,
                                                    fontWeight: 600,
                                                    color: "var(--foreground)",
                                                    borderTop: "1px solid var(--border)",
                                                }}>
                                                    {backend.backendId}
                                                </div>
                                            </div>
                                        );
                                    })}
                                </div>
                            )}
                        </article>
                    </section>

                    <section className={styles.backendSection}>
                        <article className={dashboardStyles.panel}>
                            <div className={dashboardStyles.panelHeader}>
                                <div>
                                    <h2>Backend performance</h2>
                                    <p>
                                        Historical request distribution and response times
                                    </p>
                                </div>
                            </div>

                            <div className={styles.backendTable}>
                                <div className={styles.backendTableHeader}>
                                    <span>BACKEND</span>
                                    <span>TOTAL REQUESTS</span>
                                    <span>SUCCESSFUL</span>
                                    <span>FAILED</span>
                                    <span>AVG. LATENCY</span>
                                </div>

                                {backends.map((backend) => {
                                    const percentage =
                                        (backend.totalRequests / maxBackendRequests) * 100;

                                    return (
                                        <div
                                            className={styles.backendTableRow}
                                            key={backend.backendId}
                                        >
                                            <div className={styles.backendIdentity}>
                                                <strong>{backend.backendId}</strong>
                                            </div>

                                            <div className={styles.backendVolume}>
                                                <strong>
                                                    {formatNumber(backend.totalRequests)}
                                                </strong>
                                                <span className={styles.volumeTrack}>
                                                    <span style={{ width: `${percentage}%` }} />
                                                </span>
                                            </div>

                                            <strong className={styles.successValue}>
                                                {formatNumber(backend.successfulRequests)}
                                            </strong>

                                            <strong
                                                className={
                                                    backend.failedRequests > 0
                                                        ? styles.failureValue
                                                        : styles.neutralValue
                                                }
                                            >
                                                {formatNumber(backend.failedRequests)}
                                            </strong>

                                            <strong className={styles.latencyValue}>
                                                {formatLatency(backend.averageResponseTimeMs)}
                                            </strong>
                                        </div>
                                    );
                                })}

                                {backends.length === 0 && (
                                    <p className={styles.emptyState}>
                                        No backend metrics are available for this period.
                                    </p>
                                )}
                            </div>
                        </article>
                    </section>
                </div>
            </main>
        </div>
    );
}

"use client";

import { useCallback, useEffect, useState } from "react";
import styles from "./dashboard.module.css";
import type { ReactNode } from "react";
import { createStyleRegistry } from "styled-jsx";

type Backend = {
  backendId: string;
  status: string;
  consecutiveFailures: number;
  consecutiveSuccesses: number;
  metricsAvailable: boolean;
  totalRequests: number;
  successfulRequests: number;
  failedRequests: number;
  averageResponseTimeMs: number;
  lastMetricsUpdateUtc?: string | null;
};

type TrafficSample = {
  timestampUtc?: string;
  timestamp?: string;
  requests?: number;
  cumulativeRequests?: number;
  requestCount?: number;
};

type ActivityEvent = {
  backendId: string;
  status: string;
  message: string;
  timestampUtc: string;
};

type DashboardData = {
  generatedAtUtc: string;
  healthManager: {
    status: string;
    workerRunning: boolean;
    initialSynchronizationCompleted: boolean;
    lastCompletedCycleUtc?: string | null;
  };
  summary: {
    totalRequests: number;
    successfulRequests: number;
    failedRequests: number;
    averageResponseTimeMs: number;
    activeBackends: number;
    totalBackends: number;
    allMetricsAvailable: boolean;
  };
  backends: Backend[];
  trafficHistory: TrafficSample[];
  recentActivity: ActivityEvent[];
  lastMetricsSampleUtc?: string | null;
};

type ConnectionState = "loading" | "connected" | "error";

const navigation = [
  { label: "Overview", href: "/", active: true },
  { label: "Infrastructure", href: "/infrastructure", active: false },
  { label: "Experiment Center", href: "/experimentCenter", active: false },
  { label: "Analytics", href: "/analytics", active: false },
];

const numberFormatter = new Intl.NumberFormat();

function formatNumber(value: number | undefined) {
  return numberFormatter.format(value ?? 0);
}

function formatLatency(value: number | undefined) {
  if (value === undefined || !Number.isFinite(value)) return "—";
  return `${value.toFixed(2)} ms`;
}

function formatTimeAgo(value?: string | null) {
  if (!value) return "Time unavailable";

  const timestamp = new Date(value).getTime();

  if (!Number.isFinite(timestamp)) return "Time unavailable";

  const seconds = Math.max(0, Math.floor((Date.now() - timestamp) / 1000));

  if (seconds < 60) return "Just now";
  if (seconds < 3600) return `${Math.floor(seconds / 60)} minutes ago`;
  if (seconds < 86400) return `${Math.floor(seconds / 3600)} hours ago`;

  return `${Math.floor(seconds / 86400)} days ago`;
}

function getStatusClass(status: string) {
  switch (status.toLowerCase()) {
    case "healthy":
      return styles.statusHealthy;
    case "unhealthy":
      return styles.statusUnhealthy;
    default:
      return styles.statusUnknown;
  }
}

function getTrafficValue(sample: TrafficSample) {
  return (
    sample.requests ??
    sample.requestCount ??
    0
  );
}

function getTrafficTimestamp(sample: TrafficSample) {
  return sample.timestampUtc ?? sample.timestamp ?? "";
}

export default function Home() {
  const [dashboard, setDashboard] = useState<DashboardData | null>(null);
  const [connectionState, setConnectionState] =
    useState<ConnectionState>("loading");
  const [errorMessage, setErrorMessage] = useState("");

  const loadDashboard = useCallback(async (initial = false) => {
    try {
      const response = await fetch("/api/dashboard", {
        method: "GET",
        cache: "no-store",
        headers: {
          Accept: "application/json",
        },
      });

      if (!response.ok) {
        throw new Error(`Dashboard API returned HTTP ${response.status}`);
      }

      const data = (await response.json()) as DashboardData;

      setDashboard(data);
      setConnectionState("connected");
      setErrorMessage("");
    } catch (error) {
      setConnectionState("error");

      setErrorMessage(
        error instanceof Error
          ? error.message
          : "Unable to connect to the dashboard API.",
      );

      if (initial) {
        setDashboard(null);
      }
    }
  }, []);

  useEffect(() => {
    void loadDashboard(true);

    const interval = window.setInterval(() => {
      void loadDashboard();
    }, 5000);

    return () => window.clearInterval(interval);
  }, [loadDashboard]);

  const summary = dashboard?.summary;
  const backends = dashboard?.backends ?? [];
  const activity = dashboard?.recentActivity ?? [];
  const trafficHistory = (dashboard?.trafficHistory ?? []).slice(-30);

  const totalRequests = summary?.totalRequests ?? 0;
  const successfulRequests = summary?.successfulRequests ?? 0;
  const failedRequests = summary?.failedRequests ?? 0;
  const activeBackends = summary?.activeBackends ?? 0;
  const totalBackends = summary?.totalBackends ?? 0;

  const successRate =
    totalRequests > 0
      ? (successfulRequests / totalRequests) * 100
      : null;

  const maxTraffic = Math.max(
    1,
    ...trafficHistory.map(getTrafficValue),
  );

  const trafficTotal = trafficHistory.reduce(
    (total, sample) => total + getTrafficValue(sample),
    0,
  );

  const systemHealthy =
    dashboard?.healthManager.status.toLowerCase() === "healthy" &&
    dashboard.healthManager.workerRunning &&
    activeBackends === totalBackends &&
    totalBackends > 0;

  const allMetricsAvailable =
    summary?.allMetricsAvailable ?? false;

  return (
    <div>

      <main className={styles.main} id="overview">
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

        <div className={styles.content}>
          {connectionState === "error" && (
            <div className={styles.errorBanner} role="alert">
              <div>
                <strong>Dashboard connection failed</strong>
                <span>{errorMessage}</span>
              </div>

              <button
                type="button"
                onClick={() => void loadDashboard()}
                className={styles.retryButton}
              >
                Retry
              </button>
            </div>
          )}

          <section className={styles.metricsGrid} aria-label="System metrics">
            <article className={styles.metricCard}>
              
              <div className={styles.metricBody}>
                <div className={styles.metricIcon}>
                  <svg
                    className="w-6 h-6 text-blue-600"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M7.5 21 3 16.5m0 0L7.5 12M3 16.5h13.5m0-13.5L21 7.5m0 0L16.5 12M21 7.5H7.5"
                    />
                  </svg>
                </div>

                <div className={styles.metricContent}>
                  <div className={styles.metricTop}>
                    <span>Total requests</span>
                  </div>

                  <div className={styles.metricValue}>
                    {dashboard ? formatNumber(totalRequests) : "—"}
                  </div>
                </div>
              </div>
            
            </article>

            <article className={styles.metricCard}>

              <div className={styles.metricBody}>
                <div className={styles.metricIcon}>
                  <svg
                    className="h-6 w-6"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M12 6v6h4.5m4.5 0a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z"
                    />
                  </svg>
                </div>

                <div className={styles.metricContent}>
                  <div className={styles.metricTop}>
                    <span>Average response time</span>
                  </div>

                  <div className={styles.metricValue}>
                    {dashboard
                      ? summary?.averageResponseTimeMs.toFixed(2) ?? "—"
                      : "—"}
                    <span className={styles.metricUnit}>ms</span>
                  </div>
                </div>
              </div>

            </article>

            <article className={styles.metricCard}>
              <div className={styles.metricBody}>
                
                <div className={styles.metricIcon}>
                  <svg
                    className="w-6 h-6 text-red-600"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M12 9v3.75m-9.303 3.376c-.866 1.5.217 3.374 1.948 3.374h14.71c1.73 0 2.813-1.874 1.948-3.374L13.949 3.378c-.866-1.5-3.032-1.5-3.898 0L2.697 16.126ZM12 15.75h.007v.008H12v-.008Z"
                    />
                  </svg>

                </div>

                <div className={styles.metricContent}>
                  <div className={styles.metricTop}>
                    <span>Failed requests</span>
                  </div>

                  <div className={styles.metricValue}>
                    {dashboard ? formatNumber(failedRequests) : "—"}
                  </div>
                </div>
              </div>


            </article>

            <article className={styles.metricCard}>
              
              <div className={styles.metricBody}>
                
                <div className={styles.metricIcon}>
                  <svg
                    className="w-6 h-6 text-emerald-600"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M5.25 14.25h13.5m-13.5 0a3 3 0 0 1-3-3m3 3a3 3 0 1 0 0 6h13.5a3 3 0 1 0 0-6m-16.5-3a3 3 0 0 1 3-3h13.5a3 3 0 0 1 3 3m-19.5 0a4.5 4.5 0 0 1 .9-2.7L5.737 5.1a3.375 3.375 0 0 1 2.7-1.35h7.126c1.062 0 2.062.5 2.7 1.35l2.587 3.45a4.5 4.5 0 0 1 .9 2.7m0 0a3 3 0 0 1-3 3m0 3h.008v.008h-.008v-.008Zm0-6h.008v.008h-.008v-.008Zm-3 6h.008v.008h-.008v-.008Zm0-6h.008v.008h-.008v-.008Z"
                    />
                  </svg>
                </div>

                <div className={styles.metricContent}>
                  <div className={styles.metricTop}>
                    <span>Active backends</span>
                  </div>

                  <div className={styles.metricValue}>
                    {dashboard ? (
                      <>
                        {activeBackends}
                        <span className={styles.metricUnit}>
                          / {totalBackends}
                        </span>
                      </>
                    ) : (
                      "—"
                    )}
                  </div>
                </div>
              </div>

            </article>
          </section>

          <section className={styles.primaryGrid}>
            <article className={styles.panel}>
              <div className={styles.panelHeader}>
                <div>
                  <h2>Traffic overview</h2>
                  <p>Incoming request activity over time</p>
                </div>
              </div>

              <div className={styles.chartSummary}>
                <strong>{dashboard ? formatNumber(trafficTotal) : "—"}</strong>
                <span>requests during displayed samples</span>
              </div>

              <div className={styles.chart}>
                <div className={styles.chartGrid}>
                  <span>{formatNumber(maxTraffic)}</span>
                  <span>{formatNumber(maxTraffic * 0.75)}</span>
                  <span>{formatNumber(maxTraffic * 0.5)}</span>
                  <span>{formatNumber(maxTraffic * 0.25)}</span>
                  <span>0</span>
                </div>

                <svg
                  className={styles.trafficSvg}
                  viewBox="0 0 600 180"
                  preserveAspectRatio="none"
                  role="img"
                  aria-label="Request activity from recent traffic samples"
                >
                  {[0, 45, 90, 135, 179].map((y) => (
                    <line
                      key={y}
                      x1="0"
                      y1={y}
                      x2="600"
                      y2={y}
                      className={styles.chartGridLine}
                    />
                  ))}

                  {trafficHistory.map((sample, index) => {
                    const value = getTrafficValue(sample);
                    const barWidth = Math.max(
                      2,
                      600 / Math.max(trafficHistory.length, 1) - 3,
                    );
                    const x =
                      index * (600 / Math.max(trafficHistory.length, 1)) +
                      1;
                    const height = Math.max(
                      value > 0 ? 3 : 1,
                      (value / maxTraffic) * 165,
                    );

                    return (
                      <rect
                        key={`${getTrafficTimestamp(sample)}-${index}`}
                        x={x}
                        y={180 - height}
                        width={barWidth}
                        height={height}
                        rx="3"
                        className={styles.trafficBar}
                      >
                        <title>
                          {formatNumber(value)} requests
                          {getTrafficTimestamp(sample)
                            ? ` at ${new Date(
                              getTrafficTimestamp(sample),
                            ).toLocaleTimeString()}`
                            : ""}
                        </title>
                      </rect>
                    );
                  })}
                </svg>
              </div>

              <div className={styles.chartLabels}>
                <span>Oldest</span>
                <span>Recent</span>
                <span>Latest</span>
              </div>

              {trafficHistory.length === 0 && (
                <p className={styles.chartEmpty}>
                  Traffic samples will appear as the metrics collector runs.
                </p>
              )}
            </article>

            <article className={styles.panel}>
              <div className={styles.panelHeader}>
                <div>
                  <h2>Backend distribution</h2>
                  <p>Requests handled by each instance</p>
                </div>
              </div>

              <div className={styles.distributionTotal}>
                <strong>
                  {dashboard ? formatNumber(totalRequests) : "—"}
                </strong>
                <span>Total requests since startup</span>
              </div>

              <svg
                className={styles.distributionSvg}
                viewBox="0 0 300 14"
                preserveAspectRatio="none"
                role="img"
                aria-label="Request distribution across backends"
              >
                {backends.reduce<{
                  elements: ReactNode[];
                  offset: number;
                }>(
                  (result, backend, index) => {
                    const percentage =
                      totalRequests > 0
                        ? (backend.totalRequests / totalRequests) * 100
                        : 0;

                    const width = (percentage / 100) * 300;

                    result.elements.push(
                      <rect
                        key={backend.backendId}
                        x={result.offset}
                        y="0"
                        width={width}
                        height="14"
                        className={[
                          styles.distributionOne,
                          styles.distributionTwo,
                          styles.distributionThree,
                        ][index % 3]}
                      />,
                    );

                    result.offset += width;
                    return result;
                  },
                  { elements: [], offset: 0 },
                ).elements}
              </svg>

              <div className={styles.backendLegend}>
                {backends.map((backend, index) => {
                  const percentage =
                    totalRequests > 0
                      ? (backend.totalRequests / totalRequests) * 100
                      : 0;

                  return (
                    <div
                      className={styles.legendItem}
                      key={backend.backendId}
                    >
                      <span
                        className={`${styles.legendDot} ${[
                            styles.legendOne,
                            styles.legendTwo,
                            styles.legendThree,
                          ][index % 3]
                          }`}
                      />

                      <span>{backend.backendId}</span>
                      <strong>{percentage.toFixed(1)}%</strong>
                    </div>
                  );
                })}
              </div>

              <div className={styles.distributionNote}>
                <span className={styles.noteCheck}>✓</span>
                {backends.length > 0 &&
                  Math.max(
                    ...backends.map((backend) => backend.totalRequests),
                  ) -
                  Math.min(
                    ...backends.map((backend) => backend.totalRequests),
                  ) <=
                  1
                  ? "Traffic is evenly distributed"
                  : "Live request distribution"}
              </div>
            </article>
          </section>

          <section className={styles.bottomGrid}>
            <article className={styles.panel}>
              <div className={styles.panelHeader}>
                <div>
                  <h2>Backend instances</h2>
                  <p>Current status of your backend servers</p>
                </div>
              </div>

              <div className={styles.backendTable}>
                <div className={styles.tableHeader}>
                  <strong><span>INSTANCE</span></strong>
                  <strong><span>ADDRESS</span></strong>
                  <strong><span>REQUESTS</span></strong>
                  <strong><span>STATUS</span></strong>
                </div>

                {backends.map((backend) => (
                  <div className={styles.backendRow} key={backend.backendId}>
                    <div className={styles.backendName}>
                      {backend.backendId}
                    </div>

                    <span className={styles.backendAddress}>
                      {backend.backendId}:8080
                    </span>

                    <strong>
                      {formatNumber(backend.totalRequests)}
                    </strong>

                    <span>
                      {backend.status}
                    </span>
                  </div>
                ))}

                {backends.length === 0 && (
                  <p className={styles.emptyState}>
                    {connectionState === "connected"
                      ? "No backend data is currently available."
                      : "Waiting for backend data."}
                  </p>
                )}
              </div>
            </article>

            <article className={styles.panel}>
              <div className={styles.panelHeader}>
                <div>
                  <h2>Recent activity</h2>
                  <p>Latest infrastructure events</p>
                </div>
              </div>

              <div className={styles.activityList}>
                {activity.map((event, index) => {
                  const isHealthy =
                    event.status.toLowerCase().includes("healthy") ||
                    event.status.toLowerCase().includes("recovered");

                  return (
                    <div
                      className={styles.activityItem}
                      key={`${event.backendId}-${event.timestampUtc}-${index}`}
                    >
                      <div
                        className={`${styles.activityMarker} ${isHealthy
                            ? styles.activitySuccess
                            : styles.activityInfo
                          }`}
                      >
                        {isHealthy ? "✓" : "i"}
                      </div>

                      <div className={styles.activityContent}>
                        <strong>{event.backendId}</strong>
                        <span>{event.message}</span>
                        <small>{formatTimeAgo(event.timestampUtc)}</small>
                      </div>

                      {index !== activity.length - 1 && (
                        <span className={styles.activityLine} />
                      )}
                    </div>
                  );
                })}

                {activity.length === 0 && (
                  <p className={styles.emptyState}>
                    No recent infrastructure events.
                  </p>
                )}
              </div>
            </article>
          </section>

          <footer className={styles.footer}>
            <span>Balancely Dashboard</span>
            <span>
              {connectionState === "connected"
                ? allMetricsAvailable
                  ? `Live data · Updated ${formatTimeAgo(
                    dashboard?.lastMetricsSampleUtc,
                  )}`
                  : "Live connection · Some backend metrics unavailable"
                : "Waiting for dashboard connection"}
            </span>
          </footer>
        </div>
      </main>
    </div>
  );
}

"use client";

import { useCallback, useEffect, useState } from "react";
import styles from "./experimentCenter.module.css";

type ExperimentStatus = {
    sessionId: string;
    status: "Idle" | "Running" | string;
    isRunning: boolean;
    lastActivityUtc?: string | null;
};

type ConnectionState = "loading" | "connected" | "error";
type ActionState = "start" | "stop" | null;

const navigation = [
    { label: "Overview", href: "/" },
    { label: "Infrastructure", href: "/infrastructure" },
    { label: "Experiment Center", href: "/experimentCenter" },
    { label: "Analytics", href: "/analytics" },
];

async function readErrorMessage(response: Response) {
    try {
        const body = await response.json();

        if (typeof body.message === "string" && body.message.trim()) {
            return body.message;
        }
    } catch {
        // The response may not contain JSON.
    }

    return `Request failed with HTTP ${response.status}.`;
}

function formatLastActivity(value?: string | null) {
    if (!value) return "Not available";

    const date = new Date(value);

    if (Number.isNaN(date.getTime())) return "Not available";

    return date.toLocaleString();
}

export default function ExperimentCenter() {
    const [experiment, setExperiment] =
        useState<ExperimentStatus | null>(null);
    const [connectionState, setConnectionState] =
        useState<ConnectionState>("loading");
    const [actionState, setActionState] = useState<ActionState>(null);
    const [errorMessage, setErrorMessage] = useState("");
    const [feedbackMessage, setFeedbackMessage] = useState("");

    const loadStatus = useCallback(async () => {
        try {
            const response = await fetch("/api/experiments/status", {
                method: "GET",
                cache: "no-store",
                credentials: "same-origin",
                headers: {
                    Accept: "application/json",
                },
            });

            if (!response.ok) {
                throw new Error(await readErrorMessage(response));
            }

            const data = (await response.json()) as ExperimentStatus;

            setExperiment(data);
            setConnectionState("connected");
            setErrorMessage("");
        } catch (error) {
            setConnectionState("error");
            setErrorMessage(
                error instanceof Error
                    ? error.message
                    : "Unable to connect to the Experiment Manager.",
            );
        }
    }, []);

    useEffect(() => {
        void loadStatus();

        const interval = window.setInterval(() => {
            void loadStatus();
        }, 2500);

        return () => window.clearInterval(interval);
    }, [loadStatus]);

    const handleAction = async (action: "start" | "stop") => {
        if (actionState !== null) return;

        setActionState(action);
        setErrorMessage("");
        setFeedbackMessage("");

        try {
            const response = await fetch(`/api/experiments/${action}`, {
                method: "POST",
                cache: "no-store",
                credentials: "same-origin",
                headers: {
                    Accept: "application/json",
                },
            });

            if (!response.ok) {
                throw new Error(await readErrorMessage(response));
            }

            const result = (await response.json()) as {
                message?: string;
            };

            setFeedbackMessage(
                result.message ??
                (action === "start"
                    ? "Experiment started."
                    : "Experiment stopped."),
            );

            await loadStatus();
        } catch (error) {
            setErrorMessage(
                error instanceof Error
                    ? error.message
                    : "The experiment request could not be completed.",
            );

            // A conflict can mean the state changed between polling and the action.
            await loadStatus();
        } finally {
            setActionState(null);
        }
    };

    const isRunning = experiment?.isRunning === true;
    const isConnected = connectionState === "connected";
    const isBusy = actionState !== null;

    return (
        <main className={styles.main}>
            <header className="header">
                <div className="brand">
                    <div className="brandText">
                        <span className="brandName">balancely</span>
                        <span className="brandCaption">LOAD BALANCER</span>
                    </div>
                </div>

                <nav className="navigation" aria-label="Main navigation">
                    {navigation.map((item) => {
                        const active = item.href === "/experimentCenter";

                        return (
                            <a
                                key={item.label}
                                href={item.href}
                                className={`navItem ${active ? "navItemActive" : ""}`}
                                aria-current={active ? "page" : undefined}
                                title={item.label}
                            >
                                <span>{item.label}</span>
                            </a>
                        );
                    })}
                </nav>
            </header>

            <div className={styles.content}>
                <section className={styles.pageHeading}>
                    <div>
                        <span className={styles.eyebrow}>PERFORMANCE TESTING</span>
                        <h1>Experiment Center</h1>
                        <p>
                            Run a controlled load test and observe how Balancely handles
                            incoming traffic across its backend instances.
                        </p>
                    </div>

                    <div className={styles.connectionIndicator}>
                        <span
                            className={`${styles.connectionDot} ${isConnected
                                    ? styles.connectionOnline
                                    : connectionState === "error"
                                        ? styles.connectionOffline
                                        : styles.connectionPending
                                }`}
                        />
                        {connectionState === "connected"
                            ? "Manager connected"
                            : connectionState === "error"
                                ? "Manager unavailable"
                                : "Connecting"}
                    </div>
                </section>

                {connectionState === "error" && (
                    <div className={styles.errorBanner} role="alert">
                        <div>
                            <strong>Experiment Manager connection failed</strong>
                            <span>{errorMessage}</span>
                        </div>

                        <button
                            type="button"
                            onClick={() => void loadStatus()}
                            className={styles.retryButton}
                        >
                            Retry
                        </button>
                    </div>
                )}

                {errorMessage && connectionState === "connected" && (
                    <div className={styles.errorBanner} role="alert">
                        <div>
                            <strong>Experiment request failed</strong>
                            <span>{errorMessage}</span>
                        </div>

                        <button
                            type="button"
                            onClick={() => setErrorMessage("")}
                            className={styles.dismissButton}
                            aria-label="Dismiss error"
                        >
                            Dismiss
                        </button>
                    </div>
                )}

                {feedbackMessage && (
                    <div className={styles.successBanner} role="status">
                        <span>{feedbackMessage}</span>
                        <button
                            type="button"
                            onClick={() => setFeedbackMessage("")}
                            aria-label="Dismiss message"
                        >
                            ×
                        </button>
                    </div>
                )}

                <section className={styles.experimentPanel}>
                    <div className={styles.panelHeader}>
                        <div>
                            <h2>Load test control</h2>
                            <p>
                                Start or stop the load test assigned to this browser session.
                            </p>
                        </div>

                        <span
                            className={`${styles.statusBadge} ${isRunning ? styles.statusRunning : styles.statusIdle
                                }`}
                        >
                            <span className={styles.statusDot} />
                            {connectionState === "loading"
                                ? "Loading"
                                : isConnected
                                    ? isRunning
                                        ? "Running"
                                        : "Idle"
                                    : "Unknown"}
                        </span>
                    </div>

                    <div className={styles.controlArea}>
                        <div className={styles.statusVisual}>
                            <div
                                className={`${styles.statusIcon} ${isRunning ? styles.statusIconRunning : ""
                                    }`}
                                aria-hidden="true"
                            >
                                {isRunning ? (
                                    <svg viewBox="0 0 24 24" fill="none">
                                        <rect
                                            x="6"
                                            y="6"
                                            width="12"
                                            height="12"
                                            rx="2"
                                            stroke="currentColor"
                                            strokeWidth="1.8"
                                        />
                                        <path
                                            d="M9 3v3m6-3v3M9 18v3m6-3v3M3 9h3m-3 6h3m12-6h3m-3 6h3"
                                            stroke="currentColor"
                                            strokeWidth="1.8"
                                            strokeLinecap="round"
                                        />
                                    </svg>
                                ) : (
                                    <svg viewBox="0 0 24 24" fill="none">
                                        <path
                                            d="M8 5.75a1 1 0 0 1 1.52-.85l9.2 5.75a1.6 1.6 0 0 1 0 2.7l-9.2 5.75A1 1 0 0 1 8 18.25V5.75Z"
                                            stroke="currentColor"
                                            strokeWidth="1.7"
                                            strokeLinejoin="round"
                                        />
                                    </svg>
                                )}
                            </div>

                            <div>
                                <h3>
                                    {isRunning
                                        ? "Experiment in progress"
                                        : "Ready to run an experiment"}
                                </h3>
                                <p>
                                    {isRunning
                                        ? "The load generator is currently sending traffic through the load balancer."
                                        : "Start the load test to generate traffic and evaluate backend distribution."}
                                </p>
                            </div>
                        </div>

                        <div className={styles.actionArea}>
                            {!isRunning ? (
                                <button
                                    type="button"
                                    className={styles.startButton}
                                    onClick={() => void handleAction("start")}
                                    disabled={!isConnected || isBusy}
                                >
                                    {actionState === "start" ? (
                                        <>
                                            <span className={styles.spinner} />
                                            Starting experiment...
                                        </>
                                    ) : (
                                        <>
                                            <span className={styles.playIcon}>▶</span>
                                            Start experiment
                                        </>
                                    )}
                                </button>
                            ) : (
                                <button
                                    type="button"
                                    className={styles.stopButton}
                                    onClick={() => void handleAction("stop")}
                                    disabled={!isConnected || isBusy}
                                >
                                    {actionState === "stop" ? (
                                        <>
                                            <span className={styles.spinner} />
                                            Stopping experiment...
                                        </>
                                    ) : (
                                        <>
                                            <span className={styles.stopIcon} />
                                            Stop experiment
                                        </>
                                    )}
                                </button>
                            )}

                            <span className={styles.actionHint}>
                                {isConnected
                                    ? "Your experiment runs independently in the backend."
                                    : "Connect to the Experiment Manager to control a test."}
                            </span>
                        </div>
                    </div>

                    <div className={styles.panelFooter}>
                        <div>
                            <span className={styles.footerLabel}>EXPERIMENT STATUS</span>
                            <strong>
                                {isConnected
                                    ? isRunning
                                        ? "Active"
                                        : "Not running"
                                    : "Unavailable"}
                            </strong>
                        </div>

                        <div>
                            <span className={styles.footerLabel}>LAST ACTIVITY</span>
                            <strong>
                                {isConnected
                                    ? formatLastActivity(experiment?.lastActivityUtc)
                                    : "Not available"}
                            </strong>
                        </div>

                        <div>
                            <span className={styles.footerLabel}>SESSION</span>
                            <strong>
                                {isConnected && experiment?.sessionId
                                    ? "Browser session"
                                    : "Not available"}
                            </strong>
                        </div>
                    </div>
                </section>

                <section className={styles.infoGrid}>
                    <article className={styles.infoCard}>
                        <div className={styles.infoIcon}>01</div>
                        <div>
                            <h3>Generate traffic</h3>
                            <p>
                                Start the load test to send concurrent requests through the
                                NGINX load balancer.
                            </p>
                        </div>
                    </article>

                    <article className={styles.infoCard}>
                        <div className={styles.infoIcon}>02</div>
                        <div>
                            <h3>Monitor the system</h3>
                            <p>
                                Follow backend health, request distribution, and response
                                metrics from the Overview and Analytics pages.
                            </p>
                        </div>
                    </article>

                    <article className={styles.infoCard}>
                        <div className={styles.infoIcon}>03</div>
                        <div>
                            <h3>Control your test</h3>
                            <p>
                                Stop your experiment whenever you want. Your session is
                                isolated from experiments started by other visitors.
                            </p>
                        </div>
                    </article>
                </section>

                <footer className={styles.footer}>
                    <span>Balancely Experiment Center</span>
                    <span>
                        {isConnected
                            ? "Status refreshes automatically"
                            : "Waiting for Experiment Manager"}
                    </span>
                </footer>
            </div>
        </main>
    );
}

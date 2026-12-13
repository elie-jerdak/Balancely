
import type { Metadata } from "next";
import "./globals.css";

export const metadata: Metadata = {
  title: "Balancely | Load Balancer Dashboard",
  description:
    "Monitor backend health, traffic distribution, and load balancing experiments.",
};

export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}

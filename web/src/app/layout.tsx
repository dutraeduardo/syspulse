import type { Metadata } from "next";
import "./globals.css";

/** Static application metadata for the SysPulse console. */
export const metadata: Metadata = {
  title: "SysPulse — Real-Time Linux Observability",
  description:
    "High-density Linux kernel telemetry console backed by a pure-Rust collector and .NET 9 SQLite WAL alert engine.",
};

/** Root layout applying the industrial dark theme and full-width viewport shell. */
export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>): React.JSX.Element {
  return (
    <html lang="en" className="dark">
      <body className="min-h-screen w-full bg-[#09090B] text-[#ECECF1]">
        {children}
      </body>
    </html>
  );
}

import type { Metadata } from "next";
import "./globals.css";
export const metadata: Metadata = {
  title: "AxonForge",
  description: "Industrial robotics and edge automation administration",
};
export default function RootLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}

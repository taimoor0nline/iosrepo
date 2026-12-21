"use client";
import { useEffect, useId, useRef, type ReactNode } from "react";
import { X, Plus, MoreHorizontal } from "lucide-react";
export function PageHeader({
  title,
  create,
  actions,
}: {
  title: string;
  create?: () => void;
  actions?: ReactNode;
}) {
  return (
    <header className="flex items-center justify-between gap-3 mb-5">
      <div>
        <p className="text-xs text-muted mb-1">Administration / {title}</p>
        <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
      </div>
      {(create || actions) && (
        <div className="flex flex-wrap items-center justify-end gap-2">
          {actions}
          {create && (
            <button className="btn btn-primary" onClick={create}>
              <Plus size={16} /> Create
            </button>
          )}
        </div>
      )}
    </header>
  );
}
export function Field({
  label,
  children,
}: {
  label: string;
  children: ReactNode;
}) {
  return (
    <label className="grid gap-1 font-medium text-sm">
      {label}
      {children}
    </label>
  );
}
export function ErrorState({
  error,
  retry,
}: {
  error: string;
  retry?: () => void;
}) {
  return (
    <div
      role="alert"
      className="rounded-md border border-red-200 bg-red-50 text-red-900 p-3"
    >
      {error}{" "}
      {retry && (
        <button className="btn ml-2" onClick={retry}>
          Retry
        </button>
      )}
    </div>
  );
}
export function Modal({
  title,
  children,
  close,
  busy = false,
  locale = "en",
}: {
  title: string;
  children: ReactNode;
  close: () => void;
  busy?: boolean;
  locale?: "en" | "ar";
}) {
  const ref = useRef<HTMLDialogElement>(null),
    titleId = useId();
  useEffect(() => {
    const element = ref.current;
    const previous = document.activeElement as HTMLElement | null;
    element?.showModal();
    return () => {
      element?.close();
      previous?.focus();
    };
  }, []);
  return (
    <dialog
      ref={ref}
      aria-labelledby={titleId}
      onCancel={(e) => {
        e.preventDefault();
        if (!busy) close();
      }}
    >
      <div className="flex justify-between items-center border-b border-line px-5 py-3">
        <h2 id={titleId} className="font-semibold text-lg">
          {title}
        </h2>
        <button
          type="button"
          className="icon-btn"
          aria-label={locale === "ar" ? "إغلاق النافذة" : "Close dialog"}
          disabled={busy}
          onClick={close}
        >
          <X size={18} />
        </button>
      </div>
      <div className="p-5 overflow-auto">{children}</div>
    </dialog>
  );
}
export function FormActions({
  close,
  busy,
  label = "Save",
  locale = "en",
}: {
  close: () => void;
  busy: boolean;
  label?: string;
  locale?: "en" | "ar";
}) {
  return (
    <div className="flex justify-end gap-2 pt-4">
      <button type="button" className="btn" onClick={close} disabled={busy}>
        {locale === "ar" ? "إلغاء" : "Cancel"}
      </button>
      <button type="submit" className="btn btn-primary" disabled={busy}>
        {busy ? (locale === "ar" ? "جارٍ الحفظ…" : "Working…") : label}
      </button>
    </div>
  );
}
export function Details({ values }: { values: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-1 sm:grid-cols-[minmax(100px,1fr)_2fr] gap-3">
      {values.map(([label, value]) => (
        <div className="contents" key={label}>
          <dt className="text-muted">{label}</dt>
          <dd className="break-all">{value}</dd>
        </div>
      ))}
    </dl>
  );
}
export function IconButton({
  label,
  children,
  click,
}: {
  label: string;
  children: ReactNode;
  click: () => void;
}) {
  return (
    <button
      type="button"
      aria-label={label}
      title={label}
      className="icon-btn"
      onClick={click}
    >
      {children}
    </button>
  );
}

/** Native top-layer popover prevents grid scroll containers from clipping row actions. */
export function RowMenu({
  label,
  children,
}: {
  label: string;
  children: ReactNode;
}) {
  const id = useId(),
    trigger = useRef<HTMLButtonElement>(null),
    menu = useRef<HTMLDivElement>(null);
  function position() {
    const anchor = trigger.current,
      panel = menu.current;
    if (!anchor || !panel || !panel.matches(":popover-open")) return;
    const rect = anchor.getBoundingClientRect(),
      margin = 8;
    const width = Math.min(232, window.innerWidth - 2 * margin);
    const above = rect.top - 2 * margin,
      below = window.innerHeight - rect.bottom - 2 * margin;
    const openAbove = below < panel.scrollHeight && above > below;
    const height = Math.max(40, openAbove ? above : below);
    Object.assign(panel.style, {
      width: width + "px",
      maxHeight: height + "px",
      left:
        Math.max(
          margin,
          Math.min(rect.right - width, window.innerWidth - width - margin),
        ) + "px",
      top:
        (openAbove
          ? Math.max(
              margin,
              rect.top - Math.min(height, panel.scrollHeight) - margin,
            )
          : rect.bottom + margin) + "px",
      visibility: "visible",
    });
  }
  useEffect(() => {
    function closeOnMove(e: Event) {
      if (e.target instanceof Node && menu.current?.contains(e.target)) return;
      if (menu.current?.matches(":popover-open")) menu.current.hidePopover();
    }
    window.addEventListener("resize", closeOnMove);
    window.addEventListener("scroll", closeOnMove, true);
    return () => {
      window.removeEventListener("resize", closeOnMove);
      window.removeEventListener("scroll", closeOnMove, true);
    };
  }, []);
  return (
    <>
      <button
        ref={trigger}
        type="button"
        popoverTarget={id}
        className="icon-btn"
        title={label}
        aria-label={label}
      >
        <MoreHorizontal size={18} />
      </button>
      <div
        ref={menu}
        id={id}
        popover="auto"
        className="panel p-2 shadow-md overflow-y-auto"
        style={{
          position: "fixed",
          margin: 0,
          inset: "auto",
          visibility: "hidden",
        }}
        onToggle={() => {
          if (menu.current?.matches(":popover-open")) {
            position();
            menu.current
              .querySelector<HTMLElement>("button, a")
              ?.focus({ preventScroll: true });
          } else if (menu.current) menu.current.style.visibility = "hidden";
        }}
        onClick={(e) => {
          if ((e.target as HTMLElement).closest("button, a")) {
            menu.current?.hidePopover();
            trigger.current?.focus({ preventScroll: true });
          }
        }}
      >
        <div className="grid gap-1">{children}</div>
      </div>
    </>
  );
}

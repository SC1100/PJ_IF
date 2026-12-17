import type { ReactNode } from 'react';

interface AppShellProps {
  topBar: ReactNode;
  sidebar: ReactNode;
  main: ReactNode;
  rightPanel?: ReactNode;
  isSidebarOpen: boolean;
  isSheetOpen: boolean;
  onCloseSidebar: () => void;
  onCloseSheet: () => void;
}

/**
 * 단일 컬럼 집중형 AppShell (design_draft_v1 / v2).
 * - 기본 화면은 여백이 넉넉한 단일 컬럼에 집중하고,
 * - 좌측 ≡ 드로어로 최근 상담·지원 약관·진단 도구에 접근하며,
 * - 우측 상담 시트 패널은 드로어에서 켤 때만 표시합니다.
 */
export function AppShell({
  topBar,
  sidebar,
  main,
  rightPanel,
  isSidebarOpen,
  isSheetOpen,
  onCloseSidebar,
  onCloseSheet,
}: AppShellProps) {
  return (
    <div className="flex h-full w-full flex-col overflow-hidden bg-[var(--if-bg)]">
      {topBar}

      {/* Left Slide-Over Navigation Drawer (≡) */}
      {isSidebarOpen && (
        <div className="fixed inset-0 z-50 flex">
          <div
            className="fixed inset-0 bg-[#25221e]/25 backdrop-blur-[1px] transition-opacity"
            onClick={onCloseSidebar}
            aria-hidden="true"
          />
          <div className="relative z-10 h-full w-[var(--if-sidebar-width)] max-w-[86vw] shadow-2xl">
            {sidebar}
          </div>
        </div>
      )}

      {/* Main Single-Column Workspace + Optional Sheet Panel */}
      <div className="relative flex min-h-0 flex-1 overflow-hidden">
        <main className="flex min-w-0 flex-1 flex-col overflow-hidden">{main}</main>

        {/* Desktop Right Sheet Panel (Optional, toggled from drawer) */}
        {isSheetOpen && rightPanel && (
          <div className="hidden h-full w-[var(--if-sheet-width)] shrink-0 xl:block">
            {rightPanel}
          </div>
        )}

        {/* Smaller Viewport Right Sheet Drawer */}
        {isSheetOpen && rightPanel && (
          <div className="fixed inset-0 z-40 flex justify-end xl:hidden">
            <div
              className="fixed inset-0 bg-[#25221e]/25 backdrop-blur-[1px]"
              onClick={onCloseSheet}
              aria-hidden="true"
            />
            <div className="relative z-10 h-full w-[var(--if-sheet-width)] max-w-[92vw] shadow-2xl">
              {rightPanel}
            </div>
          </div>
        )}
      </div>
    </div>
  );
}

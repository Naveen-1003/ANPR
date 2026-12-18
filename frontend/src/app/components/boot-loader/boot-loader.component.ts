import { Component, EventEmitter, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { LucideAngularModule, ShieldCheck } from 'lucide-angular';
import { AppStore } from '../../services/app-store.service';

/**
 * Full-screen loader shown to Admins on the very first load (nothing cached yet), until the gates, cameras,
 * rules, counts and the overview numbers have all arrived. If the server cannot be reached it offers a retry.
 */
@Component({
  selector: 'app-boot-loader',
  standalone: true,
  imports: [CommonModule, LucideAngularModule],
  template: `
    <div class="boot" role="alert" aria-live="polite" aria-busy="true">
      <div class="boot__card">
        <div class="boot__emblem"><lucide-icon [img]="icons.ShieldCheck" [size]="26"></lucide-icon></div>
        <div class="boot__title">SRM TRICHY</div>
        <div class="boot__sub">ANPR Gate Security</div>

        @if (store.bootState() === 'error') {
          <p class="boot__error">{{ store.serviceError() || 'Could not connect to the server.' }}</p>
          <div class="boot__actions">
            <button type="button" class="stitch-btn stitch-btn--primary" (click)="store.retryStart()">Try again</button>
            <button type="button" class="stitch-btn stitch-btn--secondary" (click)="signOut.emit()">Sign out</button>
          </div>
        } @else {
          <div class="boot__spinner" aria-hidden="true"></div>
          <div class="boot__bar" aria-hidden="true"><div class="boot__bar-fill" [style.width.%]="progress()"></div></div>
          <div class="boot__label">{{ label() }}</div>
        }
      </div>
    </div>
  `,
  styles: [
    `
      .boot { position: fixed; inset: 0; z-index: 200; background: #f8fafc; display: flex; align-items: center; justify-content: center; padding: 1.5rem; }
      .boot__card { width: 100%; max-width: 340px; display: flex; flex-direction: column; align-items: center; text-align: center; gap: 0.5rem; }
      .boot__emblem { width: 56px; height: 56px; border-radius: 16px; background: #1e2a5a; color: #fff; display: flex; align-items: center; justify-content: center; margin-bottom: 0.25rem; box-shadow: 0 8px 24px rgba(30, 42, 90, 0.25); }
      .boot__title { font-size: 20px; font-weight: 700; letter-spacing: 0.01em; color: #0f172a; }
      .boot__sub { font-size: 13px; color: #64748b; margin-bottom: 1rem; }
      .boot__spinner { width: 34px; height: 34px; border-radius: 9999px; border: 3px solid #dbeafe; border-top-color: #2563eb; animation: boot-spin 0.8s linear infinite; }
      .boot__bar { width: 100%; height: 6px; border-radius: 9999px; background: #e2e8f0; overflow: hidden; margin-top: 0.75rem; }
      .boot__bar-fill { height: 100%; background: #2563eb; border-radius: 9999px; transition: width 0.35s ease; min-width: 8%; }
      .boot__label { font-size: 12.5px; color: #475569; min-height: 1.2em; }
      .boot__error { margin: 0.5rem 0 0.75rem; font-size: 13.5px; color: #b91c1c; }
      .boot__actions { display: flex; gap: 0.5rem; }
      @keyframes boot-spin { to { transform: rotate(360deg); } }
      @media (prefers-reduced-motion: reduce) { .boot__spinner { animation-duration: 2.4s; } }
    `,
  ],
})
export class BootLoaderComponent {
  readonly store = inject(AppStore);
  @Output() signOut = new EventEmitter<void>();
  readonly icons = { ShieldCheck };

  progress(): number { return this.store.bootProgress(); }
  label(): string {
    const steps = ['Connecting to cameras…', 'Checking the database…', 'Loading settings…', 'Preparing the dashboard…', 'Almost ready…'];
    return steps[Math.min(this.store.serviceStepsDone(), steps.length - 1)];
  }
}

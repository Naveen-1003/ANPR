import { Component, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { AppStore } from '../../services/app-store.service';

@Component({
  selector: 'app-toast',
  standalone: true,
  imports: [CommonModule],
  template: `
    @if (store.toastMessage()) {
      <div class="toast" role="status" aria-live="polite">
        <span class="toast__dot"></span>
        <span>{{ store.toastMessage() }}</span>
      </div>
    }
  `,
  styles: [
    `
      .toast {
        position: fixed;
        bottom: 1.25rem;
        right: 1.25rem;
        z-index: 80;
        background-color: #0f172a;
        color: #ffffff;
        font-size: 13px;
        font-weight: 500;
        padding: 0.625rem 1rem;
        border-radius: 0.75rem;
        box-shadow: 0 10px 25px rgba(15, 23, 42, 0.25);
        display: flex;
        align-items: center;
        gap: 0.55rem;
      }

      .toast__dot {
        width: 8px;
        height: 8px;
        border-radius: 9999px;
        background-color: #2563eb;
        flex-shrink: 0;
      }
    `,
  ],
})
export class ToastComponent {
  readonly store = inject(AppStore);
}

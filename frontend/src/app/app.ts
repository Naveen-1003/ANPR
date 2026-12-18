import { Component, effect, inject, signal, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router, RouterOutlet } from '@angular/router';
import { NavbarComponent } from './components/navbar/navbar.component';
import { SidebarComponent } from './components/sidebar/sidebar.component';
import { ToastComponent } from './components/toast/toast.component';
import { BootLoaderComponent } from './components/boot-loader/boot-loader.component';
import { AuthService } from './services/auth.service';
import { AppStore } from './services/app-store.service';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [
    CommonModule,
    RouterOutlet,
    NavbarComponent,
    SidebarComponent,
    ToastComponent,
    BootLoaderComponent,
  ],
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly router = inject(Router);

  constructor() {
    // page refresh / sign-in: Admin is connected automatically, Security presses Start service
    effect(() => {
      if (this.auth.isAuthenticated()) untracked(() => void this.store.autoStartForRole());
    });
  }

  readonly mobileSidebarOpen = signal<boolean>(false);
  readonly showLogoutConfirm = signal<boolean>(false);

  onSignOut(): void {
    this.showLogoutConfirm.set(false);
    this.mobileSidebarOpen.set(false);
    this.auth.logout();
    this.store.reset();
    this.store.showToast('Signed out');
    this.router.navigate(['/login']);
  }
}

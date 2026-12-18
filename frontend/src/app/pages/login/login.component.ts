import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AlertCircle, LucideAngularModule, ShieldCheck } from 'lucide-angular';
import { AuthService } from '../../services/auth.service';
import { AppStore, apiErrorMessage } from '../../services/app-store.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './login.component.html',
  styleUrl: './login.component.scss',
})
export class LoginComponent {
  readonly auth = inject(AuthService);
  private readonly store = inject(AppStore);
  private readonly router = inject(Router);

  username = '';
  password = '';
  showPassword = false;
  readonly errorMessage = signal<string>('');
  readonly submitting = signal<boolean>(false);

  readonly icons = { ShieldCheck, AlertCircle };

  onSubmit(): void {
    if (this.submitting()) return;
    if (!this.username.trim() || !this.password) {
      this.errorMessage.set('Enter your username and password.');
      return;
    }
    this.submitting.set(true);
    this.errorMessage.set('');
    this.auth.login(this.username, this.password).subscribe({
      next: (res) => {
        this.submitting.set(false);
        this.store.reset();
        this.store.showToast(`Signed in as ${res.user.displayName}`);
        void this.router.navigate([this.auth.defaultRoute()]);
        void this.store.autoStartForRole();
      },
      error: (err) => {
        this.submitting.set(false);
        this.errorMessage.set(apiErrorMessage(err, 'Invalid username or password.'));
      },
    });
  }
}

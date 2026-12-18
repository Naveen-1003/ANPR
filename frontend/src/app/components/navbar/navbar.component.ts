import { Component, EventEmitter, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { LucideAngularModule, Menu, Search, ShieldCheck } from 'lucide-angular';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';

@Component({
  selector: 'app-navbar',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './navbar.component.html',
  styleUrl: './navbar.component.scss',
})
export class NavbarComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly router = inject(Router);

  @Output() toggleSidebar = new EventEmitter<void>();

  searchInput = '';

  readonly icons = { Menu, Search, ShieldCheck };

  onSearchSubmit(): void {
    const query = this.searchInput.trim();
    this.store.globalSearchQuery.set(query);
    this.router.navigate(['/access-logs'], {
      queryParams: query ? { vehicle: query } : {},
    });
  }
}

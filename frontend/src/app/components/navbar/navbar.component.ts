import { Component, EventEmitter, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { LucideAngularModule, Menu, ShieldCheck } from 'lucide-angular';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';

@Component({
  selector: 'app-navbar',
  standalone: true,
  imports: [CommonModule, RouterLink, LucideAngularModule],
  templateUrl: './navbar.component.html',
  styleUrl: './navbar.component.scss',
})
export class NavbarComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);

  @Output() toggleSidebar = new EventEmitter<void>();

  readonly icons = { Menu, ShieldCheck };
}

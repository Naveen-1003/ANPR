import { Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink, RouterLinkActive } from '@angular/router';
import {
  AlertTriangle,
  Car,
  Clock,
  DoorOpen,
  LayoutGrid,
  LogOut,
  LucideAngularModule,
  Radio,
  Settings,
  Video,
} from 'lucide-angular';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';

@Component({
  selector: 'app-sidebar',
  standalone: true,
  imports: [CommonModule, RouterLink, RouterLinkActive, LucideAngularModule],
  templateUrl: './sidebar.component.html',
  styleUrl: './sidebar.component.scss',
})
export class SidebarComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);

  @Input() mobileOpen = false;
  @Output() closeMobile = new EventEmitter<void>();
  @Output() logoutClick = new EventEmitter<void>();

  readonly icons = {
    LayoutGrid,
    Radio,
    Car,
    Clock,
    AlertTriangle,
    DoorOpen,
    Video,
    Settings,
    LogOut,
  };

  onNavClick(): void {
    this.closeMobile.emit();
  }
}

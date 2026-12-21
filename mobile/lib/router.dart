import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'core/session.dart';
import 'features/approvals/approvals_page.dart';
import 'features/approvals/doc_page.dart';
import 'features/auth/company_page.dart';
import 'features/auth/login_page.dart';
import 'features/home/home_page.dart';
import 'features/home/notifications_page.dart';
import 'features/hub/hub_page.dart';
import 'features/lookup/lookup_page.dart';
import 'features/me/delegations_page.dart';
import 'features/me/help_page.dart';
import 'features/me/me_page.dart';
import 'features/purchase/advances_page.dart';
import 'features/reports/report_detail_pages.dart';
import 'features/reports/reports_page.dart';
import 'features/requests/requests_page.dart';
import 'features/sales/customer_page.dart';
import 'features/sales/einvoices_page.dart';
import 'features/sales/order_journey_page.dart';
import 'features/sales/orders_page.dart';
import 'shell.dart';

final routerProvider = Provider<GoRouter>((ref) {
  final refresh = ValueNotifier(0);
  ref.listen(sessionProvider, (_, _) => refresh.value++);
  ref.onDispose(refresh.dispose);
  return GoRouter(
    initialLocation: '/home',
    refreshListenable: refresh,
    redirect: (context, st) {
      final s = ref.read(sessionProvider);
      final at = st.matchedLocation;
      if (s == null) return at == '/login' ? null : '/login';
      if (s.companyId == null) return at == '/company' ? null : '/company';
      if (at == '/login' || at == '/company') return '/home';
      return null;
    },
    routes: [
      GoRoute(path: '/login', builder: (_, _) => const LoginPage()),
      GoRoute(path: '/company', builder: (_, _) => const CompanyPage()),
      StatefulShellRoute.indexedStack(
        builder: (_, _, nav) => Shell(nav: nav),
        branches: [
          StatefulShellBranch(
            routes: [
              GoRoute(
                path: '/home',
                builder: (_, _) => const HomePage(),
                routes: [GoRoute(path: 'notifications', builder: (_, _) => const NotificationsPage())],
              ),
            ],
          ),
          StatefulShellBranch(
            routes: [GoRoute(path: '/approvals', builder: (_, _) => const ApprovalsPage())],
          ),
          StatefulShellBranch(
            routes: [
              GoRoute(
                path: '/reports',
                builder: (_, _) => const ReportsPage(),
                routes: [
                  GoRoute(path: 'pl', builder: (_, _) => const PlReportPage()),
                  GoRoute(path: 'cash', builder: (_, _) => const CashReportPage()),
                  GoRoute(
                    path: 'debt/:account',
                    builder: (_, st) => DebtReportPage(account: st.pathParameters['account'] == '331' ? '331' : '131'),
                  ),
                  GoRoute(
                    path: 'top/:what',
                    builder: (_, st) => TopReportPage(what: st.pathParameters['what'] == 'items' ? 'items' : 'customers'),
                  ),
                ],
              ),
            ],
          ),
          StatefulShellBranch(
            routes: [
              GoRoute(
                path: '/apps',
                builder: (_, _) => const HubPage(),
                routes: [
                  GoRoute(path: 'requests', builder: (_, _) => const RequestsPage()),
                  GoRoute(
                    path: 'partners',
                    builder: (_, _) => const LookupPage(what: 'partners'),
                  ),
                  GoRoute(
                    path: 'items',
                    builder: (_, _) => const LookupPage(what: 'items'),
                  ),
                  GoRoute(
                    path: 'orders/:kind',
                    builder: (_, st) =>
                        OrdersPage(kind: const ['SO', 'QT', 'PR', 'PO'].contains(st.pathParameters['kind']) ? st.pathParameters['kind']! : 'SO'),
                  ),
                  GoRoute(
                    path: 'customer/:id',
                    builder: (_, st) => CustomerPage(id: int.tryParse(st.pathParameters['id']!) ?? 0),
                  ),
                  GoRoute(path: 'einvoices', builder: (_, _) => const EInvoicesPage()),
                  GoRoute(path: 'advances', builder: (_, _) => const AdvancesPage()),
                ],
              ),
            ],
          ),
          StatefulShellBranch(
            routes: [
              GoRoute(
                path: '/me',
                builder: (_, _) => const MePage(),
                routes: [
                  GoRoute(path: 'delegations', builder: (_, _) => const DelegationsPage()),
                  GoRoute(path: 'help', builder: (_, _) => const HelpPage()),
                ],
              ),
            ],
          ),
        ],
      ),
      // Chi tiết chứng từ / đề nghị / đơn hàng (mở từ danh sách duyệt, đề nghị, thông báo).
      GoRoute(
        path: '/doc/:kind/:id',
        builder: (_, st) => DocPage(kind: st.pathParameters['kind']!, id: int.parse(st.pathParameters['id']!)),
      ),
      // Hành trình đơn bán / đơn mua (mở từ màn chi tiết đơn).
      GoRoute(path: '/journey/:id', builder: (_, st) => OrderJourneyPage(id: int.parse(st.pathParameters['id']!))),
    ],
  );
});

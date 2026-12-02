# TechHub UI test report

Date: 2026-11-27

## Automated tests passed

- Application suite: **161 checks passed**. The suite retains the existing authentication, authorization, SQLite migration/integrity, CRUD, checkout, password, and mail regression checks. New checks exercise preference-file round trips for English/Arabic and Light/Dark, invalid preference fallback, all four language/theme combinations, RTL/LTR and flow direction, accessible names, translated placeholders, typed-value preservation, English/Arabic validation messages, localized dynamic unread counts, and repeated language-change completion.
- Mail proxy suite: **45 checks passed**.
- WinForms project built in Debug and Release with 0 warnings and 0 errors. The Release WinForms build used `MyForm/bin/Phase3Release/net8.0-windows` because the normal Release output assembly was locked. The mail proxy Release build passed with 0 warnings and 0 errors.
- The application self-test used the current default local database at `%LOCALAPPDATA%\TechHub\techhub.db` and asserted that existing user, product, order, and message counts remained unchanged. It did not inspect admin presence or password hashes. Migration/workflow checks used isolated temporary databases; demo users are in a separate synthetic database.

## Source inspection only

All 14 existing UserControls and MainForm were inspected in source. The source confirms that the controls are hosted by the existing MainForm architecture, theme application reaches current and newly added controls, grid screens use shared styling and empty-state helpers, and preference selection is saved without changing SQLite schema.

Source inspection is not evidence that a screen rendered or that a user completed its workflow. No screen listed below is marked as interactively passed.

## Interactive test status

Interactive inspection was completed on an isolated demo database for the login and customer-registration pages. The login hero no longer overlaps its supporting copy. Arabic login and registration displayed RTL labels and fields; the phone label is translated; every registration field and both actions fit in the tested window. Switching back to English returned to the same page without leaving the UI in a loading state. These were visual checks, not submitted authentication or registration workflows. No screenshot artifact was saved.

The admin and customer demo accounts were authenticated and their roles checked through `AppService` during isolated database creation. The demo database refuses to be overwritten by a repeated seed command, and its file hash remained unchanged on that refusal.

A second isolated database under `TestData/Phase3SeedCheck` verified that initial seeding removes its lock file and that a repeated seed leaves the database hash unchanged. It is not used by the demo launcher.

Sign-in submission, registration submission, password reset, email verification, customer/admin workflows, checkout, CRUD, resizing, and DPI scaling remain untested interactively. The `build.ps1` default Release copy also encountered a locked assembly; a separate-output Release build passed.

## Manual verification checklist

Run these checks against a disposable QA database and test email configuration. Do not use production credentials or send mail to a real customer.

- [ ] Login: valid, invalid, inactive, and empty credentials; show/hide password; repeated-click protection; keyboard tab order. Visual layout was checked in English and Arabic only.
- [ ] Registration: required fields, invalid email/phone, mismatched passwords, successful customer registration, and no customer-to-admin path. Arabic/English layout was visually checked; submission remains pending.
- [ ] Password reset and email verification: neutral messages, invalid/expired code, resend behavior, loading state, and success state with the configured test mail service.
- [ ] Customer navigation: shop, orders, contact, account, sign-out, and return navigation.
- [ ] Product catalog: image/card layout, search, category filter, no-result state, stock status, and window resize.
- [ ] Cart and checkout: add/remove quantities, empty cart, stock errors, valid checkout, order confirmation, and resulting order history.
- [ ] Account and contact: field validation, profile save, password change, support submission, empty inbox, and success/error feedback.
- [ ] Administrator navigation and overview: each admin page, summary loading, refresh, and navigation in both directions.
- [ ] Catalog administration: product and category create/edit/archive/delete, image preview, validation, confirmation, and empty state.
- [ ] Orders: search/filter, details, status updates, email failure feedback, and empty history.
- [ ] Users: role/status filters, search, account changes, password reset, verification, and protected last-admin behavior.
- [ ] Messages: search, unread/read filters, details, mark-read, reply, loading, and empty inbox.
- [ ] Banners: image preview, save, delete confirmation, and empty state.
- [ ] Settings: mail controls, language/theme selection, save confirmation, and restart persistence.
- [ ] Repeat relevant screens in English-Light, English-Dark, Arabic-Light, and Arabic-Dark. Check Arabic shaping, mirrored navigation, grids, forms, and dialog text. Theme/language switch speed and Arabic login/register layout were visually checked in the isolated demo; the remaining combinations/screens need review.
- [ ] Resize to the 960×620 minimum and a larger display. Check 100%, 125%, and 150% scaling, text/button clipping, scroll behavior, grid horizontal scrolling, and keyboard accessibility names.

## Release decision

Automated regression and project builds pass. The login and registration visual issues shown in the supplied screenshot were corrected and verified in the isolated demo. Full customer/admin workflow and DPI acceptance remains pending.

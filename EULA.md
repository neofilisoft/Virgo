# Virgo Engine End User License Agreement (EULA)

Version 1.0, effective 28 December 2026.

Copyright 2026 Balmung Interactive. All rights reserved.

This End User License Agreement ("EULA") governs commercial use of the Virgo engine, editor and toolchain ("Virgo", "the Engine") by partners, studios, contractors and any party granted written authorization by Balmung Interactive ("Licensor"). Read it together with `LICENSE` (Apache License 2.0) and with any signed agreement you hold with the Licensor.

## 1. Definitions

1.1 "Engine" means the Virgo source code, editor (`Virgo.exe`), build tools, shaders, documentation and any binary distribution published by the Licensor.

1.2 "Licensed Party" means an individual or legal entity that holds a valid commercial authorization issued by the Licensor, either through a signed agreement or through written approval delivered by the Licensor.

1.3 "Authorized User" means an employee or contractor of a Licensed Party who uses the Engine on that party's behalf. Authorized Users must be bound by terms at least as protective as this EULA.

1.4 "Product" means a game, application, tool or service created by a Licensed Party using the Engine.

1.5 "Editor Binary" means any compiled build of the Virgo editor and its launcher tools distributed by the Licensor.

## 2. Relationship to the open source license

2.1 The Engine is distributed under the Apache License 2.0 as stated in `LICENSE`. That license grants perpetual, worldwide, royalty free rights to use, modify and redistribute the Engine, commercially or otherwise, subject to its own conditions.

2.2 This EULA does not reduce, revoke or restrict any right granted to you by the Apache License 2.0 for the open source distribution.

2.3 This EULA adds terms for commercial activities that the Apache License 2.0 does not grant, including use of the Virgo name and logos, redistribution of the official Editor Binary, access to priority support, and participation in the partner program.

2.4 If this EULA conflicts with the Apache License 2.0 on any matter the Apache License 2.0 governs, the Apache License 2.0 controls for that open source use. If this EULA conflicts with a signed commercial agreement between you and the Licensor, the signed agreement controls.

## 3. Commercial grant

3.1 Subject to this EULA, the Licensor grants each Licensed Party a non-exclusive, non-transferable, worldwide license to use the Engine to develop, publish and monetize Products.

3.2 The grant covers unlimited Products, unlimited commercial revenue, and unlimited build machines operated by the Licensed Party and its Authorized Users.

3.3 The grant does not limit the platforms you may ship on. The Engine currently renders through the OpenGL backend on Windows, Linux and macOS. Vulkan, Direct3D 12 and Metal adapters can be enumerated today; device creation for those backends is not yet implemented, so shipping on those backends requires work described in `Docs/How.md`.

## 4. Activities requiring written authorization

The following require prior written authorization from the Licensor. Unauthorized use terminates the commercial grant in Section 3 without refund.

4.1 Redistributing the Editor Binary, or a modified Editor Binary, outside the Licensed Party's organization.

4.2 Using the names "Virgo", "Virgo Engine" or any Balmung Interactive logo, icon or trademark in marketing, store listings, splash screens or domain names, except for factual statements such as "Built with Virgo".

4.3 Offering the Engine, or a derivative intended as an engine, framework or engine-as-a-service, to third parties as a competing product.

4.4 Removing, obscuring or altering copyright, license or attribution notices in the Engine source or binaries.

4.5 Providing commercial support, hosting or managed services for the Engine to third parties.

## 5. Obligations of Licensed Parties

5.1 Retain the Apache License 2.0 notice and this EULA in source distributions you make available outside your organization.

5.2 Mark modified Engine files with a prominent notice stating that you changed them, as required by Apache License 2.0, Section 4(b).

5.3 Comply with every third-party license listed in Section 6 for the components your Product ships.

5.4 Keep Authorized User access under your control. You are responsible for the acts of your Authorized Users under this EULA.

5.5 Report known security defects in the Engine to the Licensor before public disclosure, when a coordinated disclosure is practicable.

## 6. Third party components

6.1 The Engine incorporates third-party software under its own terms. Your Product must comply with those terms where the component is redistributed in source or binary form.

| Component | Purpose | License | Notice file |
| --- | --- | --- | --- |
| MonoGame Framework | platform and graphics host | Microsoft Public License (MS-PL) | `Engine/Source/Framework/Content/LICENSE.txt` |
| DotRecast | navmesh generation and pathfinding | zlib style, Copyright (c) 2015 Mikko Mononen, Piotr Piastucki, Choi Ikpil | `ThirdParty/DotRecast/LICENSE.txt` |
| Jolt Physics | 3D rigid body physics, optional build | MIT, Copyright 2021 Jorrit Rouwe | `ThirdParty/jolt/JoltPhysics/LICENSE` |
| StbImageSharp, StbImageWriteSharp | image decode and encode | per upstream notice | `ThirdParty/StbImageSharp`, `ThirdParty/StbImageWriteSharp` |

6.2 The Licensor does not grant you rights to third-party components beyond what their own licenses provide. You are responsible for verifying that every component enabled in your build is appropriate for your distribution channels.

6.3 The MS-PL and MIT terms require retaining their copyright and permission notices in distributions of the affected binaries. Ship those notices with your Product.

## 7. Support and updates

7.1 Support scope, response times and update cadence are defined solely by your signed commercial agreement. Absent such an agreement, the Engine is provided without support obligation.

7.2 The Licensor may change, deprecate or remove Engine APIs between versions. `Docs/How.md` records current limitations so that integrations are not built on unverified assumptions.

7.3 Nothing in this EULA entitles a Licensed Party to future versions, roadmap commitments or platform certifications unless the signed agreement states so.

## 8. Ownership and contributions

8.1 The Licensor retains all rights, title and interest in the Engine, including the Virgo name, logos and documentation, subject only to the licenses granted in `LICENSE` and this EULA.

8.2 Each Licensed Party retains ownership of its Products, assets and Product source code. Nothing in this EULA transfers Product ownership to the Licensor.

8.3 Contributions submitted to the Engine repository are licensed under Apache License 2.0, Section 5, unless you explicitly mark them as "Not a Contribution".

## 9. Warranties and disclaimer

9.1 THE ENGINE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE, TITLE AND NON-INFRINGEMENT.

9.2 The Licensor does not warrant that the Engine is error free, that it meets your performance targets, or that a given graphics backend, platform or toolchain combination is production ready. Current backend status is documented in `Docs/How.md` and must be evaluated before you commit to a shipping plan.

9.3 You are solely responsible for determining the appropriateness of using the Engine for your Product and for assuming all risks associated with that use, including certification, age rating, platform policy compliance and data protection obligations.

## 10. Limitation of liability

10.1 TO THE MAXIMUM EXTENT PERMITTED BY APPLICABLE LAW, THE LICENSOR AND ITS CONTRIBUTORS SHALL NOT BE LIABLE FOR ANY INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY OR CONSEQUENTIAL DAMAGES, OR FOR LOST PROFITS, LOST REVENUE, LOSS OF DATA, BUSINESS INTERRUPTION OR COST OF SUBSTITUTE SERVICES, ARISING FROM OR RELATED TO THIS EULA OR THE USE OF THE ENGINE.

10.2 TO THE MAXIMUM EXTENT PERMITTED BY APPLICABLE LAW, THE TOTAL AGGREGATE LIABILITY OF THE LICENSOR UNDER THIS EULA SHALL NOT EXCEED THE AMOUNTS PAID BY THE LICENSED PARTY TO THE LICENSOR FOR THE ENGINE DURING THE TWELVE MONTHS PRECEDING THE EVENT GIVING RISE TO THE CLAIM.

10.3 Nothing in this section limits liability that cannot be limited under applicable law, including liability for gross negligence, willful misconduct or death and personal injury.

## 11. Term and termination

11.1 This EULA remains in effect while you use the Engine or hold a commercial authorization.

11.2 The Licensor may terminate the commercial grant in Section 3 if you materially breach this EULA and fail to cure the breach within thirty days of written notice.

11.3 Termination of the commercial grant does not revoke rights already granted to you under Apache License 2.0 for the open source distribution, and does not affect Products already released to the public.

11.4 On termination of a commercial authorization, you must stop using Licensor marks, stop redistributing the Editor Binary, and remove access for Authorized Users whose authorization derived from the terminated relationship.

## 12. Governing law and disputes

12.1 This EULA is governed by the laws of the jurisdiction stated in your signed commercial agreement. If no agreement states a jurisdiction, the laws of the Licensor's principal place of business apply, excluding conflict of law rules.

12.2 Before commencing formal proceedings, both parties agree to attempt good faith resolution for thirty days after written notice of a dispute.

## 13. Entire agreement and severability

13.1 This EULA, together with `LICENSE` and any signed commercial agreement, is the entire agreement between you and the Licensor regarding commercial use of the Engine.

13.2 If a provision of this EULA is held unenforceable, the remaining provisions stay in effect and the unenforceable provision is replaced by an enforceable provision that best reflects the original intent.

13.3 A waiver of any provision is effective only in writing and only for the instance waived.

## 14. Acceptance

14.1 You accept this EULA by using the Engine commercially, by signing a commercial agreement that references this document, or by receiving written authorization from the Licensor.

14.2 If you do not accept this EULA, do not use the Engine commercially and do not redistribute the Editor Binary. You may still use the Engine under the Apache License 2.0 terms in `LICENSE`.

## 15. Contact

Authorization requests, partner program inquiries and licensing questions are handled by Balmung Interactive through the contact channels published on the Virgo repository.

Copyright 2026 Balmung Interactive. All rights reserved.


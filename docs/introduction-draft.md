# When valid XML stops being enough for a payment address

On 13 November 2026, the lab's synthetic debtor address could still pass with a free-text-only line. One day later on the modeled Swift CBPR+ cutoff, the same message still passes the fixture structure gate and is rejected by the address policy. The distinction matters in a migration because the data owner needs to know which field must be supplied, while the payments engineer needs to know which gate produced the outcome.

I built a small C#/.NET 10 lab that runs offline. Its three sample messages compare a hybrid address, free text, and an ambiguous town. The demo links to the checked fields and shows the original values. The source package includes the handwritten oracle, the boundary tests, and the decision record for using a local structural profile.

For the next version I added batch ingestion and a dated comparison. The same six-document fixture pack runs from CSV and XML manifests. After the cutoff the data team's export contains two debtor addresses, one that needs explicit town and country fields and one whose town must be verified at source.

The examples are synthetic. The offline result is scoped to the selected address rules and the fixture profile.

**Suggested résumé line**

Built a C#/.NET 10 ISO 20022 address preflight that separates XML fixture structure checks from date-sensitive CBPR+ address rules and exports original field values with role-specific reasons for operator review.

Pouria Jamali · author and maintainer

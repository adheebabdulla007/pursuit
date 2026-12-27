import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft } from 'lucide-react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { createJob, fetchJobById, updateJob } from '../api/jobs'
import { JobForm } from '../components/jobs/JobForm'
import { Alert } from '../components/ui/Alert'
import { Card } from '../components/ui/Card'
import { Skeleton } from '../components/ui/Skeleton'
import type { CreateJobRequest, Job } from '../types/job'

function NewJob() {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const mutation = useMutation({
    mutationFn: (values: CreateJobRequest) => createJob(values),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['employer', 'jobs'] }),
        queryClient.invalidateQueries({ queryKey: ['jobs'] }),
      ])
      navigate('/employer/jobs')
    },
  })

  return (
    <>
      {mutation.error && <Alert className="mt-6" variant="danger">{mutation.error.message}</Alert>}
      <Card className="mt-6">
        <JobForm
          submitLabel="Publish job"
          pendingLabel="Publishing…"
          isPending={mutation.isPending}
          onSubmit={(values) => mutation.mutate(values)}
        />
      </Card>
    </>
  )
}

function ExistingJob({ job }: { job: Job }) {
  // The form's text comes from this copy, so its version must too. A background refetch
  // may load a newer version, and sending that one would hide somebody else's edit.
  const [baseline, setBaseline] = useState(job)
  const queryClient = useQueryClient()
  const mutation = useMutation({
    mutationFn: (values: CreateJobRequest) => updateJob(baseline.id, {
      ...values, isActive: baseline.isActive, version: baseline.version,
    }),
    onSuccess: async (saved) => {
      setBaseline(saved)
      queryClient.setQueryData(['job', saved.id], saved)
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['employer', 'jobs'] }),
        queryClient.invalidateQueries({ queryKey: ['jobs'] }),
      ])
    },
  })

  return (
    <>
      {mutation.error && <Alert className="mt-6" variant="danger">{mutation.error.message}</Alert>}
      {mutation.isSuccess && <Alert className="mt-6" variant="success">Job changes saved.</Alert>}
      <Card className="mt-6">
        <JobForm
          initialValues={job}
          submitLabel="Save changes"
          pendingLabel="Saving…"
          isPending={mutation.isPending}
          onSubmit={(values) => mutation.mutate(values)}
        />
      </Card>
    </>
  )
}

export default function JobEditorPage() {
  const { id } = useParams<{ id: string }>()
  const isEditing = Boolean(id)
  const jobQuery = useQuery({ queryKey: ['job', id], queryFn: () => fetchJobById(id!), enabled: isEditing })
  // Cached data can predate a change made from the job list, so wait for the current version.
  const isReady = jobQuery.isFetchedAfterMount

  return (
    <div className="min-h-screen bg-canvas px-4 py-8 sm:px-6 lg:px-8">
      <div className="mx-auto max-w-3xl">
        <Link to="/employer/jobs" className="inline-flex items-center gap-2 text-sm font-semibold text-ink hover:text-action"><ArrowLeft size={16} aria-hidden="true" /> My jobs</Link>
        <header className="mt-5 border-b border-line pb-5">
          <p className="text-sm font-bold uppercase tracking-[0.16em] text-action">Employer desk</p>
          <h1 className="mt-1 text-3xl font-extrabold tracking-[-0.03em] text-ink">{isEditing ? 'Edit job' : 'Post a job'}</h1>
          <p className="mt-2 text-sm text-muted">Give candidates enough concrete detail to decide whether the role fits.</p>
        </header>
        {!isEditing && <NewJob />}
        {isEditing && !isReady && <Skeleton className="mt-6 h-[32rem]" aria-label="Loading job" />}
        {isReady && jobQuery.error && <Alert className="mt-6" variant="danger">{jobQuery.error.message}</Alert>}
        {isReady && jobQuery.data && <ExistingJob key={jobQuery.data.id} job={jobQuery.data} />}
      </div>
    </div>
  )
}
